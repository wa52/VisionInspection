namespace VisionInspection.Comm;

public readonly record struct CommSendOutcome(bool Ok, string? Error)
{
    public static CommSendOutcome Fail(string error) => new(false, error);
    public static readonly CommSendOutcome Success = new(true, null);
}

public readonly record struct CommReceiveOutcome(bool Ok, string Text, bool TimedOut, string? Error)
{
    public static CommReceiveOutcome Got(string text) => new(true, text, false, null);
    public static readonly CommReceiveOutcome Timeout = new(true, "", true, null);
    public static CommReceiveOutcome Fail(string error) => new(false, "", false, error);
}

public interface ICommRuntime
{
    CommSendOutcome Send(string deviceName, string text);
    CommReceiveOutcome Receive(string deviceName, int timeoutMs);
    bool IsHeld(string deviceName);
}
