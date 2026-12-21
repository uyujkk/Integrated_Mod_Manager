using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

// OV-13: one change at a time per loader folder, whoever starts it.
public sealed class DeploymentGateTests
{
    private static readonly string Loader = Path.Combine(Path.GetTempPath(), "imm-gate", "Mods");

    [Fact]
    public void ASecondRequestForTheSameFolder_IsRefusedUntilTheFirstEnds()
    {
        var gate = new DeploymentGate();
        DeploymentContext first = new("toggle", "repo", Loader, @"C:\repo\Hero\Red", "Hero");

        DeploymentLease? lease = gate.TryEnter(first);
        Assert.NotNull(lease);
        Assert.Null(gate.TryEnter(new DeploymentContext("combination", "repo", Loader)));
        Assert.Same(first, gate.Holder(Loader));

        lease.Dispose();
        Assert.Null(gate.Holder(Loader));
        using DeploymentLease? again = gate.TryEnter(new DeploymentContext("combination", "repo", Loader));
        Assert.NotNull(again);
    }

    [Theory]
    [InlineData("upper")]
    [InlineData("trailing")]
    public void TheSameFolderWrittenDifferently_IsOneFolder(string spelling)
    {
        var gate = new DeploymentGate();
        using DeploymentLease? lease = gate.TryEnter(new DeploymentContext("toggle", "repo", Loader));
        string other = spelling == "upper" ? Loader.ToUpperInvariant() : Loader + Path.DirectorySeparatorChar;

        Assert.Null(gate.TryEnter(new DeploymentContext("toggle", "repo", other)));
    }

    [Fact]
    public void AnotherFolder_IsNotBlocked()
    {
        var gate = new DeploymentGate();
        using DeploymentLease? lease = gate.TryEnter(new DeploymentContext("toggle", "repo", Loader));

        using DeploymentLease? other = gate.TryEnter(new DeploymentContext("toggle", "other", Loader + "2"));
        Assert.NotNull(other);
    }

    [Fact]
    public void RequestsWithoutAFolder_StillExcludeEachOther()
    {
        var gate = new DeploymentGate();
        using DeploymentLease? lease = gate.TryEnter(new DeploymentContext("toggle", "repo", "  "));

        Assert.NotNull(lease);
        Assert.Null(gate.TryEnter(new DeploymentContext("toggle", "repo", string.Empty)));
    }

    [Fact]
    public async Task AnErrorInsideTheLease_FreesTheFolder()
    {
        var gate = new DeploymentGate();

        await Assert.ThrowsAsync<IOException>(async () =>
        {
            using DeploymentLease lease = gate.TryEnter(new DeploymentContext("toggle", "repo", Loader))!;
            await Task.Yield();
            throw new IOException("Injected");
        });

        Assert.Null(gate.Holder(Loader));
        Assert.False(gate.AnyHeld);
    }

    [Fact]
    public void ALeaseDisposedTwice_DoesNotFreeALaterChange()
    {
        var gate = new DeploymentGate();
        DeploymentLease first = gate.TryEnter(new DeploymentContext("toggle", "repo", Loader))!;
        first.Dispose();
        DeploymentContext second = new("combination", "repo", Loader);
        using DeploymentLease? later = gate.TryEnter(second);

        first.Dispose();

        Assert.Same(second, gate.Holder(Loader));
    }

    [Fact]
    public async Task ManyRequestsAtOnce_LetExactlyOneIn()
    {
        var gate = new DeploymentGate();
        using var start = new ManualResetEventSlim();
        int entered = 0;
        DeploymentLease?[] leases = new DeploymentLease?[16];

        Task[] requests = Enumerable.Range(0, leases.Length).Select(index => Task.Run(() =>
        {
            start.Wait();
            leases[index] = gate.TryEnter(new DeploymentContext("toggle", "repo", Loader, "mod" + index));
            if (leases[index] is not null) Interlocked.Increment(ref entered);
        })).ToArray();
        start.Set();
        await Task.WhenAll(requests);

        Assert.Equal(1, entered);
        foreach (DeploymentLease? lease in leases) lease?.Dispose();
        Assert.False(gate.AnyHeld);
    }
}
