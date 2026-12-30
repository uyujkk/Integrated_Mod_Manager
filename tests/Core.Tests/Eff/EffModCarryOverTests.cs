using IntegratedModManager.Core.Eff;

namespace IntegratedModManager.Core.Tests.Eff;

public sealed class EffModCarryOverTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("imm-carry-over-").FullName;
    private string Old => Path.Combine(_root, "old");
    private string Made => Path.Combine(_root, "made");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Ini(string id, params (string Section, string Variable, string Key, string Name, string Values, string Default)[] switches)
        => "[Mod]\r\nformat=3\r\nid=" + id + "\r\ncontrols=ini\r\n\r\n"
            + string.Concat(switches.Select(item => $"[{item.Section}]\r\nkey={item.Key}\r\ntype=cycle\r\n{item.Variable}={item.Values}\r\nlabel={item.Name}\r\n\r\n"))
            + string.Concat(switches.Select(item => $"[Parameter_{item.Variable[1..]}]\r\nvariable={item.Variable}\r\ntype=int\r\ndefault={item.Default}\r\npersist=true\r\n\r\n"));

    private static void Write(string folder, string ini)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "mod.ini"), ini);
    }

    [Fact]
    public void TheIdTheSwitchesAndThePicturesOfTheOldOneGoIntoTheNewOne()
    {
        // The user renamed the first switch, gave it the other one's key, and lets it begin with 1.
        Write(Old, Ini("Coat", ("KeySwitch1", "$coat", "ALT+2", "外套", "0,1", "1"), ("KeySwitch2", "$hat", "ALT+1", "toggle_2", "0,1,2", "0")));
        File.WriteAllText(Path.Combine(Old, "preview.png"), "the user's");
        File.WriteAllText(Path.Combine(Old, "notes.txt"), "of the old one");
        // In the new one the sections have changed places.
        Write(Made, Ini("Coat-2", ("KeySwitch1", "$hat", "ALT+2", "toggle_2", "0,1,2", "0"), ("KeySwitch2", "$coat", "ALT+1", "toggle_1", "0,1", "0"), ("KeySwitch3", "$new", "ALT+3", "toggle_3", "0,1", "0")));
        string before = File.ReadAllText(Path.Combine(Old, "mod.ini"));

        Assert.Empty(EffModCarryOver.Into(Old, Made));

        Assert.Equal("Coat", EffModManifest.Read(Made)!.Id);
        EffModSwitch[] now = [.. EffModTuning.Read(Made).OrderBy(item => item.Variable, StringComparer.Ordinal)];
        Assert.Equal([("$coat", "外套", "ALT+2", "1"), ("$hat", "toggle_2", "ALT+1", "0"), ("$new", "toggle_3", "ALT+3", "0")], now.Select(item => (item.Variable, item.Name, item.Key, item.Default)));
        Assert.Equal("the user's", File.ReadAllText(Path.Combine(Made, "preview.png")));
        Assert.False(File.Exists(Path.Combine(Made, "notes.txt")));
        Assert.Equal(before, File.ReadAllText(Path.Combine(Old, "mod.ini")));
    }

    [Fact]
    public void WhatTheNewOneHasNoPlaceForIsNamedAndTheRestIsKept()
    {
        Write(Old, Ini("Coat", ("KeySwitch1", "$coat", "CTRL+J", "Coat", "0,1,2", "2"), ("KeySwitch2", "$gone", "CTRL+K", "Gone", "0,1", "0")));
        Write(Made, Ini("Made", ("KeySwitch1", "$coat", "ALT+1", "toggle_1", "0,1", "0")));

        Assert.Equal(["Coat", "Gone"], EffModCarryOver.Into(Old, Made).Order(StringComparer.Ordinal));

        EffModSwitch now = Assert.Single(EffModTuning.Read(Made));
        Assert.Equal(("Coat", "CTRL+J", "0"), (now.Name, now.Key, now.Default));
        Assert.Equal("Coat", EffModManifest.Read(Made)!.Id);
    }

    [Fact]
    public void AnOldOneThatCannotBeReadIsAnError()
    {
        Directory.CreateDirectory(Old);
        Write(Made, Ini("Made"));
        Assert.Throws<IOException>(() => EffModCarryOver.Into(Old, Made));
        Assert.Equal("Made", EffModManifest.Read(Made)!.Id);
    }
}
