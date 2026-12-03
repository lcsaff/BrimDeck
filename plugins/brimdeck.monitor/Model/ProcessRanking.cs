namespace BrimDeck.Core;

public static class ProcessRanking
{
    // The list with every app's processes folded into one entry that carries their sums and the app's name, ranked by sort.
    // Only what is in the list is summed. An app's GPU comes from gpu, per engine (GpuProcessUsage); null without it.
    public static IReadOnlyList<ProcessSample> Folded(IEnumerable<ProcessSample> list, ProcessSort sort, GpuProcessUsage? gpu = null)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, List<ProcessSample>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in list)
        {
            if (!groups.TryGetValue(sample.Id, out var group)) { groups[sample.Id] = group = []; order.Add(sample.Id); }
            group.Add(sample);
        }
        int Heavier(ProcessSample first, ProcessSample second) => sort switch
        {
            ProcessSort.Cpu when first.CpuPercent != second.CpuPercent => second.CpuPercent.CompareTo(first.CpuPercent),
            ProcessSort.Gpu when (first.GpuPercent ?? 0) != (second.GpuPercent ?? 0) => (second.GpuPercent ?? 0).CompareTo(first.GpuPercent ?? 0),
            ProcessSort.Memory when first.MemoryBytes != second.MemoryBytes => second.MemoryBytes.CompareTo(first.MemoryBytes),
            ProcessSort.Cpu => second.MemoryBytes.CompareTo(first.MemoryBytes),
            ProcessSort.Gpu => second.CpuPercent.CompareTo(first.CpuPercent),
            _ => second.CpuPercent.CompareTo(first.CpuPercent)
        };
        var entries = order.Select(key =>
        {
            var group = groups[key];
            group.Sort(Heavier);
            var head = group[0];
            if (head.AppKey is null || group.Count == 1) return head;
            return head with
            {
                CpuPercent = group.Sum(sample => sample.CpuPercent), MemoryBytes = (ulong)group.Sum(sample => (decimal)sample.MemoryBytes),
                GpuPercent = gpu?.Of(group.Select(sample => sample.Pid)),
                Members = group.Select(sample => new ProcessMember(sample.Name, sample.CpuPercent, sample.MemoryBytes, sample.GpuPercent)).ToList()
            };
        }).ToList();
        entries.Sort(Heavier);
        return entries;
    }
}
