namespace HomeStudio.Client.Services;

/// <summary>Where an autosaving form stands, shown by the SaveState component.</summary>
public enum SaveStatus
{
    Idle,
    Unsaved,
    Saving,
    Saved,
    Failed
}
