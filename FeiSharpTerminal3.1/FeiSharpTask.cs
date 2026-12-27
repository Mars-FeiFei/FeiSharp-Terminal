namespace FeiSharpStudio;

/// <summary>
/// FeiSharp's script-level asynchronous handle.  It deliberately exposes a
/// small, language-oriented API instead of leaking System.Threading.Tasks.Task
/// into scripts.
/// </summary>
public sealed class FeiSharpTask
{
    private readonly System.Threading.Tasks.Task<object?> _operation;

    internal FeiSharpTask(System.Threading.Tasks.Task<object?> operation) => _operation = operation;

    // Script-visible members deliberately use FeiSharp's lower-camel naming.
    public bool isCompleted => _operation.IsCompleted;
    public bool isFaulted => _operation.IsFaulted;
    public bool isRunning => !_operation.IsCompleted;
    public string status => _operation.Status.ToString();

    internal object? AwaitResult() => _operation.GetAwaiter().GetResult();

    public object? awaitResult() => AwaitResult();

    public override string ToString() => $"task({status})";
}
