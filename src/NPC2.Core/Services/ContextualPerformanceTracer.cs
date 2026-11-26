// [ContextualPerformanceTracer.cs] - Final Version with Both Group-Specific and Comprehensive Reporting
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace NPC2.Core.Services;

public static class ContextualPerformanceTracer
{
    private static readonly ConcurrentDictionary<Guid, ProfileData> Stats = new();
    private static readonly AsyncLocal<string?> CurrentContext = new();
    private static readonly AsyncLocal<Guid?> CurrentParentId = new();

    private class ProfileData
    {
        public string FunctionName { get; }
        public string Context { get; }
        public Guid Id { get; }
        public Guid? ParentId { get; }
        public double TotalMilliseconds { get; set; }
        public long CallCount { get; set; }
        public double MaxMilliseconds { get; set; }
        public ConcurrentBag<ProfileData> Children { get; } = new();

        public ProfileData(string functionName, string context, Guid id, Guid? parentId)
        {
            FunctionName = functionName;
            Context = context;
            Id = id;
            ParentId = parentId;
        }
    }

    private class ReportNode
    {
        public string FunctionName { get; }
        public long TotalCalls { get; set; }
        public double TotalMilliseconds { get; set; }
        public double MaxMilliseconds { get; set; }
        public List<ReportNode> Children { get; } = new();

        public ReportNode(string functionName)
        {
            FunctionName = functionName;
        }
    }

    public static void Reset()
    {
        Stats.Clear();
        CurrentContext.Value = null;
        CurrentParentId.Value = null;
        Debug.WriteLine($"--- ContextualPerformanceTracer Reset ---");
    }

    public static IDisposable BeginContext(string contextName)
    {
        CurrentContext.Value = contextName;
        return new ContextScope();
    }

    public static IDisposable Trace(string functionName, string? detail = null)
    {
        string contextToUse = CurrentContext.Value ?? "No Batch Context";
        string fullFunctionName = detail == null ? functionName : $"{functionName}[{detail}]";
        Guid? parentId = CurrentParentId.Value;
        var newId = Guid.NewGuid();
        var data = new ProfileData(fullFunctionName, contextToUse, newId, parentId);
        Stats.TryAdd(newId, data);
        CurrentParentId.Value = newId;
        return new Tracer(newId);
    }

    /// <summary>
    /// RESTORED: Generates a comprehensive, hierarchical report for ALL contexts traced since the last Reset().
    /// This is the replacement for your call in SettingsViewModel.cs.
    /// </summary>
    public static string GenerateDetailedReport(string reportTitle)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"\n================= DETAILED PERFORMANCE REPORT: [{reportTitle}] =================");

        if (Stats.IsEmpty)
        {
            sb.AppendLine("No performance data was recorded.");
            sb.AppendLine("========================================================================================");
            Debug.WriteLine(sb.ToString());
            return sb.ToString();
        }

        // Group all traced data by the context they ran in.
        IEnumerable<IGrouping<string, ProfileData>> allContexts = Stats.Values.GroupBy(d => d.Context);

        foreach (IGrouping<string, ProfileData>? contextGroup in allContexts.OrderBy(g => g.Key))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"\n--- Context: {contextGroup.Key} ---");
            sb.AppendLine("Function                               |      Calls |     Total (ms) |     Avg (ms) |     Max (ms)");
            sb.AppendLine("---------------------------------------+------------+----------------+--------------+--------------");

            var groupStats = contextGroup.ToList();
            List<ProfileData> rootNodes = BuildCallTree(groupStats);
            ReportNode aggregatedRoot = AggregateNodes(rootNodes);

            foreach (ReportNode? node in aggregatedRoot.Children.OrderByDescending(c => c.TotalMilliseconds))
            {
                PrintNode(sb, node, 0);
            }
        }

        sb.AppendLine("========================================================================================");
        Debug.WriteLine(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    /// Generates a report for a single, specified group. Still available for the Patcher's specific use case.
    /// </summary>
    public static string GenerateReportForGroup(string groupName, bool showFunctionStats = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"\n================= PERFORMANCE REPORT for Group: [{groupName}] =================");

        var groupStats = Stats.Values.Where(d => d.Context.Equals(groupName, StringComparison.Ordinal)).ToList();

        if (groupStats.Count == 0)
        {
            sb.AppendLine("No performance data was recorded for this group.");
            sb.AppendLine("=====================================================================================");
            Debug.WriteLine(sb.ToString());
            return sb.ToString();
        }

        var mainLoopIterations = groupStats.Where(s => s.FunctionName == "Patcher.MainLoopIteration").ToList();
        long totalNpcsProcessed = mainLoopIterations.Count;
        double totalNpcProcessingTime = mainLoopIterations.Sum(s => s.TotalMilliseconds);

        if (totalNpcsProcessed > 0)
        {
            double avgTimePerNpc = totalNpcProcessingTime / totalNpcsProcessed;
            sb.AppendLine(CultureInfo.InvariantCulture, $"Total NPCs Processed: {totalNpcsProcessed}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Total Cycle Time:     {totalNpcProcessingTime:N2} ms");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Average Time per NPC: {avgTimePerNpc:N4} ms");
        }
        else
        {
            sb.AppendLine("No 'Patcher.MainLoopIteration' calls were traced for this group.");
        }

        if (showFunctionStats)
        {
            sb.AppendLine("\n--- Sub-function Details (Hierarchical) ---");
            sb.AppendLine("Function                               |      Calls |     Total (ms) |     Avg (ms) |     Max (ms)");
            sb.AppendLine("---------------------------------------+------------+----------------+--------------+--------------");

            List<ProfileData> rootNodes = BuildCallTree(groupStats);
            ReportNode aggregatedRoot = AggregateNodes(rootNodes);
            foreach (ReportNode? node in aggregatedRoot.Children.OrderByDescending(c => c.TotalMilliseconds))
            {
                PrintNode(sb, node, 0);
            }
        }

        sb.AppendLine("=====================================================================================");
        Debug.WriteLine(sb.ToString());
        return sb.ToString();
    }

    #region Helper Methods for Reporting
    private static List<ProfileData> BuildCallTree(IEnumerable<ProfileData> flatList)
    {
        var nodeDict = flatList.ToDictionary(n => n.Id);
        var rootNodes = new List<ProfileData>();

        foreach (ProfileData node in flatList)
        {
            if (node.ParentId.HasValue && nodeDict.TryGetValue(node.ParentId.Value, out ProfileData? parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                rootNodes.Add(node);
            }
        }
        return rootNodes;
    }

    private static ReportNode AggregateNodes(IEnumerable<ProfileData> nodes)
    {
        var root = new ReportNode("root");
        var queue = new Queue<(IEnumerable<ProfileData> sourceNodes, ReportNode parentReportNode)>();
        if (nodes.Any())
        {
            queue.Enqueue((nodes, root));
        }

        while (queue.Count > 0)
        {
            (IEnumerable<ProfileData>? currentLevelNodes, ReportNode? parentReportNode) = queue.Dequeue();

            IEnumerable<ReportNode> groupedByName = currentLevelNodes
                .GroupBy(n => n.FunctionName)
                .Select(g =>
                {
                    var aggregatedNode = new ReportNode(g.Key)
                    {
                        TotalCalls = g.Count(),
                        TotalMilliseconds = g.Sum(n => n.TotalMilliseconds),
                        MaxMilliseconds = g.Max(n => n.MaxMilliseconds),
                    };

                    IEnumerable<ProfileData> allChildren = g.SelectMany(n => n.Children);
                    if (allChildren.Any())
                    {
                        queue.Enqueue((allChildren, aggregatedNode));
                    }

                    return aggregatedNode;
                });

            parentReportNode.Children.AddRange(groupedByName);
        }
        return root;
    }

    private static void PrintNode(StringBuilder sb, ReportNode node, int depth)
    {
        if (node.TotalCalls <= 0)
        {
            return;
        }

        double avg = node.TotalMilliseconds / node.TotalCalls;
        string indent = new string(' ', depth * 2);
        string funcName = $"{indent}{node.FunctionName}";

        const int NameColumnWidth = 38;
        funcName = funcName.Length > NameColumnWidth
            ? string.Concat(funcName.AsSpan(0, NameColumnWidth - 3), "...")
            : funcName.PadRight(NameColumnWidth);

        sb.AppendLine(CultureInfo.InvariantCulture, $"{funcName} | {node.TotalCalls,10} | {node.TotalMilliseconds,14:N2} | {avg,12:N4} | {node.MaxMilliseconds,12:N2}");

        foreach (ReportNode? child in node.Children.OrderByDescending(c => c.TotalMilliseconds))
        {
            PrintNode(sb, child, depth + 1);
        }
    }
    #endregion

    #region Private Helper Classes
    private class Tracer : IDisposable
    {
        private readonly Guid _traceId;
        private readonly Guid? _parentIdOnExit;
        private readonly Stopwatch _stopwatch;

        public Tracer(Guid traceId)
        {
            _traceId = traceId;
            // Tolerant for the same reason as Dispose below: Reset() can clear the map
            // between the entry being registered and this running.
            _parentIdOnExit = Stats.TryGetValue(traceId, out ProfileData? entry) ? entry.ParentId : null;
            _stopwatch = Stopwatch.StartNew();
        }

        public void Dispose()
        {
            _stopwatch.Stop();

            // Reset() clears Stats wholesale, and it can legitimately fire while an outer
            // scope is still open — a patch run resets the tracer, so driving one from inside
            // another traced operation (as the headless PatchVerify harness does from the
            // startup pipeline) leaves this entry gone. Indexing threw KeyNotFoundException
            // and took the whole app down from a finally block. A vanished entry just means
            // the measurement was discarded; a diagnostic must never be able to crash the app.
            if (Stats.TryGetValue(_traceId, out ProfileData? data))
            {
                data.TotalMilliseconds = _stopwatch.Elapsed.TotalMilliseconds;
                data.MaxMilliseconds = data.TotalMilliseconds;
                data.CallCount = 1;
            }

            CurrentParentId.Value = _parentIdOnExit;
        }
    }

    private class ContextScope : IDisposable
    {
        public void Dispose()
        {
            CurrentContext.Value = null;
        }
    }
    #endregion
}
