using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Eff;

/// <summary>
/// The tools EFF's author publishes for other programs: downloaded on the user's click, never part of this app. Of them the
/// app uses the check that EFF Mod Manager and the Blender add-on use too, so all three say the same about a Mod.
/// <para>
/// The check is a DLL. It runs in a process of its own, this app's program started with <see cref="CheckVerb"/>: whatever
/// happens in it, the window goes on.
/// </para>
/// </summary>
public static class EffTools
{
    public const string CheckVerb = "--eff-check";
    private const string FolderPrefix = "tools-v";
    private const string Library = @"EFF_Native_Tools\nativepack\eff_author_assets.dll";
    private const long MaxUnpackedBytes = 1024L * 1024 * 1024;

    /// <summary>The checking library of the newest tools in the folder; null when they have not been downloaded.</summary>
    public static string? FindLibrary(string folder)
        => !Directory.Exists(folder) ? null : Directory.GetDirectories(folder, FolderPrefix + "*")
            .Select(path => (Path: Path.Combine(path, Library), Version: Version.TryParse(Path.GetFileName(path)[FolderPrefix.Length..], out Version? version) ? version : null))
            .Where(found => found.Version is not null && File.Exists(found.Path)).OrderByDescending(found => found.Version).Select(found => found.Path).FirstOrDefault();

    /// <summary>Unpacks a downloaded package, whose SHA-256 has been checked; older tools go once the new ones are whole.</summary>
    public static string Unpack(string package, Version version, string folder)
    {
        string target = Path.Combine(folder, FolderPrefix + version), fresh = Path.Combine(folder, "unpacking-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (ZipArchive zip = ZipFile.OpenRead(package))
            {
                long total = 0;
                foreach (ZipArchiveEntry entry in zip.Entries.Where(entry => !Path.EndsInDirectorySeparator(entry.FullName)))
                {
                    if ((total += entry.Length) > MaxUnpackedBytes) throw new InvalidDataException("EFF's tools are too large.");
                    string path = PathSafety.ResolveInsideDirectory(fresh, entry.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
            }
            if (!File.Exists(Path.Combine(fresh, Library))) throw new InvalidDataException("EFF's tools have no checking library.");
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(fresh, target);
        }
        finally { if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true); }
        foreach (string old in Directory.GetDirectories(folder, FolderPrefix + "*").Where(path => !string.Equals(path, target, StringComparison.OrdinalIgnoreCase)))
        {
            try { Directory.Delete(old, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return Path.Combine(target, Library);
    }

    /// <summary>What the check finds wrong with these Format 3 Mods, by their folder. One it says nothing about is not in it.</summary>
    /// <param name="program">This app's own program, or in tests a stand-in.</param>
    public static async Task<IReadOnlyDictionary<string, string>> CheckAsync(string program, string library, IReadOnlyCollection<string> roots, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        string work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "imm-eff-check-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string list = Path.Combine(work, "mods.txt"), answers = Path.Combine(work, "answers.txt");
            await File.WriteAllLinesAsync(list, roots, cancellationToken);
            var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { CheckVerb, library, list, answers }) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("The check did not start.");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException)
            {
                process.Kill();
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException("EFF's check took too long.");
            }
            string[] lines = File.Exists(answers) ? await File.ReadAllLinesAsync(answers, cancellationToken) : [];
            if (process.ExitCode != 0 || lines.Length != roots.Count) throw new InvalidOperationException($"EFF's check stopped with {process.ExitCode} after {lines.Length} of {roots.Count} Mods.");
            return Answers(roots, lines);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>One line for each Mod asked about: "0" when it is fine, else its number and the reason.</summary>
    internal static Dictionary<string, string> Answers(IEnumerable<string> roots, IEnumerable<string> lines)
        => roots.Zip(lines).Where(pair => !pair.Second.StartsWith("0\t", StringComparison.Ordinal))
            .ToDictionary(pair => pair.First, pair => Reason(pair.Second[(pair.Second.IndexOf('\t') + 1)..]), StringComparer.OrdinalIgnoreCase);

    private static string Reason(string answer) => answer.StartsWith("FAIL ", StringComparison.Ordinal) ? answer[5..].Trim() : answer.Trim();

    /// <summary>The other process: asks the library about each Mod of the list and writes one line for each.</summary>
    public static int RunCheck(string[] args)
    {
        if (args.Length != 4 || args[0] != CheckVerb) return 2;
        nint library = NativeLibrary.Load(args[1]);
        var check = Marshal.GetDelegateForFunctionPointer<ValidateManifest>(NativeLibrary.GetExport(library, "EFF_AuthorAssets_ValidateManifestW"));
        using var answers = new StreamWriter(args[3], append: false, new UTF8Encoding(false)) { AutoFlush = true };
        byte[] answer = new byte[256 * 1024];
        foreach (string root in File.ReadAllLines(args[2]))
        {
            byte[] manifest = File.ReadAllBytes(Path.Combine(root, EffModManifest.FileName));
            Array.Clear(answer);
            int code = check(root, manifest, (nuint)manifest.Length, answer, (nuint)answer.Length);
            int end = Array.IndexOf(answer, (byte)0);
            answers.WriteLine(code + "\t" + Encoding.UTF8.GetString(answer, 0, end < 0 ? answer.Length : end).ReplaceLineEndings(" "));
        }
        return 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ValidateManifest([MarshalAs(UnmanagedType.LPWStr)] string root, byte[] manifest, nuint size, byte[] answer, nuint capacity);
}
