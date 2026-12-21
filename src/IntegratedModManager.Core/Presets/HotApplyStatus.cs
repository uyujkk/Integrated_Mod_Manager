namespace IntegratedModManager.Core.Presets;

/// <summary>
/// Where one hot apply stands (OV-08): writing values to d3dx_user.ini and asking the loader to read them with F10.
/// The loader sends no receipt, so the furthest it gets is <see cref="CheckInGame"/>: nothing here ever says the game
/// shows the result.
/// </summary>
public enum HotApplyStage
{
    /// <summary>The Mod is being made the deployed one and the values read; nothing written yet.</summary>
    Preparing,

    /// <summary>The values are in d3dx_user.ini; the reload key is not out yet.</summary>
    Written,

    /// <summary>The reload key went out; the file is held read-only while the loader reads it.</summary>
    ReloadSent,

    /// <summary>The key arrived and the file kept the values; whether the game shows them is for the player to check.</summary>
    CheckInGame,

    /// <summary>It stopped short; <see cref="HotApplyStatus.Failure"/> says where.</summary>
    Failed
}

public enum HotApplyFailure
{
    None,

    /// <summary>The values are written but F10 did not go out: sending F10 again is enough.</summary>
    KeyNotSent,

    /// <summary>The loader saved over the file before F10, so no key was sent and the values are gone.</summary>
    OverwrittenBeforeReload,

    /// <summary>F10 went out but the file changed afterwards: the values may not have been read.</summary>
    FileOverwritten,

    /// <summary>Writing or deploying failed.</summary>
    Error
}

/// <param name="Subject">What is being applied, such as the slot's name.</param>
/// <param name="Detail">The reason given for a failure, if any.</param>
public sealed record HotApplyStatus(HotApplyStage Stage, string Subject, HotApplyFailure Failure = HotApplyFailure.None, string? Detail = null)
{
    /// <summary>Still running: a new switch or a retry waits for it.</summary>
    public bool IsBusy => Stage is HotApplyStage.Preparing or HotApplyStage.Written or HotApplyStage.ReloadSent;

    /// <summary>
    /// Only F10 is missing: sending it again finishes the apply without deploying or writing again. Any other failure
    /// needs the values written again, which is what clicking the slot does.
    /// </summary>
    public bool CanRetryReload => Stage == HotApplyStage.Failed && Failure == HotApplyFailure.KeyNotSent;

    /// <summary>The outcome of the reload once the values were written.</summary>
    public static HotApplyStatus FromReload(string subject, LoaderHotReloadResult result) => result switch
    {
        { Overwritten: true } => new(HotApplyStage.Failed, subject, HotApplyFailure.OverwrittenBeforeReload),
        { ReloadSent: false } => new(HotApplyStage.Failed, subject, HotApplyFailure.KeyNotSent, result.SendError),
        { FileKept: false } => new(HotApplyStage.Failed, subject, HotApplyFailure.FileOverwritten),
        _ => new(HotApplyStage.CheckInGame, subject)
    };
}
