namespace NPC_Plugin_Chooser_2.BackEnd;

public interface ISettingsSaveRequester
{
    void RequestThrottledSave();
}

public sealed class NoOpSettingsSaveRequester : ISettingsSaveRequester
{
    public void RequestThrottledSave() { }
}
