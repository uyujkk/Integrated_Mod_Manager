using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

// OV-08: a hot apply never reads as "applied in game"; only a missing F10 may be retried without writing again.
public sealed class HotApplyStatusTests
{
    [Fact]
    public void FromReload_KeySentAndFileKeptAsksToCheckInGame()
    {
        HotApplyStatus status = HotApplyStatus.FromReload("Battle", new LoaderHotReloadResult(true, true, null));

        Assert.Equal(HotApplyStage.CheckInGame, status.Stage);
        Assert.Equal(HotApplyFailure.None, status.Failure);
        Assert.False(status.IsBusy);
        Assert.False(status.CanRetryReload);
    }

    [Fact]
    public void FromReload_KeyNotSentFailsAndOnlyThatCanBeRetried()
    {
        HotApplyStatus status = HotApplyStatus.FromReload("Battle", new LoaderHotReloadResult(false, true, "window closed"));

        Assert.Equal(HotApplyStage.Failed, status.Stage);
        Assert.Equal(HotApplyFailure.KeyNotSent, status.Failure);
        Assert.Equal("window closed", status.Detail);
        Assert.True(status.CanRetryReload);
    }

    [Theory]
    [InlineData(false, false, true, HotApplyFailure.OverwrittenBeforeReload)]
    [InlineData(true, false, false, HotApplyFailure.FileOverwritten)]
    public void FromReload_AFileTheLoaderChangedFailsWithoutARetry(bool sent, bool kept, bool overwritten, HotApplyFailure failure)
    {
        HotApplyStatus status = HotApplyStatus.FromReload("Battle", new LoaderHotReloadResult(sent, kept, null, overwritten));

        Assert.Equal(HotApplyStage.Failed, status.Stage);
        Assert.Equal(failure, status.Failure);
        Assert.False(status.CanRetryReload);
    }

    [Theory]
    [InlineData(HotApplyStage.Preparing, true)]
    [InlineData(HotApplyStage.Written, true)]
    [InlineData(HotApplyStage.ReloadSent, true)]
    [InlineData(HotApplyStage.CheckInGame, false)]
    [InlineData(HotApplyStage.Failed, false)]
    public void IsBusy_UntilTheReloadIsOver(HotApplyStage stage, bool busy)
        => Assert.Equal(busy, new HotApplyStatus(stage, "Battle").IsBusy);

    [Fact]
    public void CanRetryReload_NotForAnErrorBeforeWriting()
        => Assert.False(new HotApplyStatus(HotApplyStage.Failed, "Battle", HotApplyFailure.Error, "disk full").CanRetryReload);
}
