namespace NPC_Plugin_Chooser_2.BackEnd;

public interface IRunLog
{
    void AppendLog(string message, bool isError = false, bool forceLog = false);
}
