using System;

namespace FeiSharpStudio;

/// <summary>
/// Coordinates inexpensive, cooperative collections while a script is running.
/// CLR ownership remains the source of truth: a value is reclaimable as soon as
/// it is no longer reachable from the parser's variables, class instances,
/// closures, or host callbacks.  This class only gives short-lived script
/// allocations a timely generation-0 collection point; it never keeps script
/// values alive and it never performs a blocking full-heap collection.
/// </summary>
internal sealed class AutomaticMemoryManager
{
    // Sampling prevents a tight loop of tiny statements from repeatedly asking
    // the GC for work.  Four MiB is deliberately above normal parser overhead.
    private const int StatementSampleInterval = 128;
    private const long AllocationThresholdBytes = 4 * 1024 * 1024;

    private int _statementsSinceSample;
    private long _lastAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false);

    internal long AutomaticCollectionCount { get; private set; }

    internal void OnStatementCompleted()
    {
        if (++_statementsSinceSample < StatementSampleInterval)
        {
            return;
        }

        _statementsSinceSample = 0;
        long allocatedBytes = GC.GetTotalAllocatedBytes(precise: false);
        if (allocatedBytes - _lastAllocatedBytes < AllocationThresholdBytes)
        {
            return;
        }

        _lastAllocatedBytes = allocatedBytes;
        // The runtime already performs automatic collections.  This is an
        // additional safe point for allocation-heavy interpreted loops, kept
        // non-blocking and limited to gen-0 so normal execution is not paused
        // by a user-level full collection.
        GC.Collect(0, GCCollectionMode.Optimized, blocking: false, compacting: false);
        AutomaticCollectionCount++;
    }
}
