using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Multiplayer.Common.Util;

/// <summary>
/// Awaits a task and, when inline is set, resumes every awaiter on the thread that completes the task, in the order
/// they started waiting. A plain await resumes only the first awaiter of a task on that thread and queues the others
/// to the thread pool. The server completes its join point and init data tasks on the server thread, so the connection
/// states that wait for them resume there too instead of racing the server loop. Without inline it waits the way a
/// plain await does.
/// </summary>
public readonly struct InlineTaskAwaitable<T> : INotifyCompletion
{
    private readonly Task<T> task;
    private readonly bool inline;

    public InlineTaskAwaitable(Task<T> task, bool inline)
    {
        this.task = task;
        this.inline = inline;
    }

    public InlineTaskAwaitable<T> GetAwaiter() => this;

    public bool IsCompleted => task.IsCompleted;

    public T GetResult() => task.GetAwaiter().GetResult();

    public void OnCompleted(Action continuation)
    {
        if (inline)
            task.ContinueWith(_ => continuation(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        else
            task.GetAwaiter().OnCompleted(continuation);
    }
}

public static class InlineTaskAwaitableExtensions
{
    public static InlineTaskAwaitable<T> ResumeInline<T>(this Task<T> task, bool inline = true) => new(task, inline);
}
