namespace NPC2.Services;

public interface ISettingsSaveRequester
{
    void RequestThrottledSave();
}

public sealed class NoOpSettingsSaveRequester : ISettingsSaveRequester
{
    public void RequestThrottledSave() { }
}
