using Microsoft.Diagnostics.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ProcDumpGui
{
    public static class DumpAnalyzer
    {
        public static DumpAnalysisResult AnalyzeManagedHeap(string dumpFile, int topCount)
        {
            if (string.IsNullOrWhiteSpace(dumpFile) || !File.Exists(dumpFile))
            {
                throw new FileNotFoundException("Dump 文件不存在。", dumpFile);
            }

            if (topCount <= 0)
            {
                topCount = 200;
            }

            using (var target = DataTarget.LoadDump(dumpFile))
            {
                var clrInfo = target.ClrVersions.FirstOrDefault();
                if (clrInfo == null)
                {
                    throw new InvalidOperationException("没有在 dump 中找到 CLR。请确认这是 .NET 进程的 Full Dump。");
                }

                var runtime = clrInfo.CreateRuntime();
                var heap = runtime.Heap;

                var groups = new Dictionary<string, TypeMemoryInfo>(StringComparer.Ordinal);
                ulong totalSize = 0;
                long totalCount = 0;

                foreach (var obj in heap.EnumerateObjects())
                {
                    var type = obj.Type;
                    var typeName = type == null ? "<unknown>" : type.Name;
                    var size = obj.Size;

                    TypeMemoryInfo item;
                    if (!groups.TryGetValue(typeName, out item))
                    {
                        item = new TypeMemoryInfo { TypeName = typeName };
                        groups.Add(typeName, item);
                    }

                    item.Count++;
                    item.TotalBytes += size;
                    totalSize += size;
                    totalCount++;
                }

                var ordered = groups.Values
                    .OrderByDescending(x => x.TotalBytes)
                    .ThenByDescending(x => x.Count)
                    .Take(topCount)
                    .ToList();

                for (var i = 0; i < ordered.Count; i++)
                {
                    ordered[i].Rank = i + 1;
                    ordered[i].TotalHeapBytes = totalSize;
                }

                return new DumpAnalysisResult
                {
                    ClrVersion = clrInfo.Version.ToString(),
                    ObjectCount = totalCount,
                    TotalBytes = totalSize,
                    Types = ordered
                };
            }
        }
    }

    public class DumpAnalysisResult
    {
        public string ClrVersion { get; set; }
        public long ObjectCount { get; set; }
        public ulong TotalBytes { get; set; }
        public IList<TypeMemoryInfo> Types { get; set; }
    }

    public class TypeMemoryInfo
    {
        public int Rank { get; set; }
        public string TypeName { get; set; }
        public long Count { get; set; }
        public ulong TotalBytes { get; set; }
        public ulong TotalHeapBytes { get; set; }

        public double TotalMb
        {
            get { return Math.Round(TotalBytes / 1024d / 1024d, 2); }
        }

        public double AverageBytes
        {
            get { return Count == 0 ? 0 : Math.Round(TotalBytes / (double)Count, 1); }
        }

        public double Percent
        {
            get { return TotalHeapBytes == 0 ? 0 : Math.Round(TotalBytes * 100d / TotalHeapBytes, 2); }
        }
    }
}
