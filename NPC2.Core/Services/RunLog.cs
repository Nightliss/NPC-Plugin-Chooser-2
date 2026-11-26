namespace NPC2.Services;

public interface IRunLog
{
    void AppendLog(string message, bool isError = false, bool forceLog = false);
}
