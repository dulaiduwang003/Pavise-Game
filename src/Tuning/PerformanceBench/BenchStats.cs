using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 台架一次运行的统计 输入是每帧用时和输入延迟三个时刻 不依赖界面和系统状态 测试直接调用
    internal sealed class BenchStats
    {
        internal int Frames;
        internal double AverageFps;
        internal double Low1Fps;
        internal double Low01Fps;
        internal double MedianFrameMs;
        internal int Stutters;
        internal double AverageCpuMs;
        internal int LatencySamples;
        internal double LatencyMedianMs = -1;
        internal double LatencyP95Ms = -1;
        internal double DeliveryMedianMs = -1;

        // 卡顿 帧用时超过中位数 2.5 倍且至少多 4 毫秒
        internal const double StutterRatio = 2.5, StutterMinimumExtraMs = 4.0;

        internal static BenchStats From(float[] frameMs, float[] cpuMs, int frames, long[] posted, long[] received, long[] presented, int latencies, long frequency)
        {
            var stats = new BenchStats();
            if (frames > 0)
            {
                var sorted = new double[frames];
                double total = 0, cpu = 0;
                for (int i = 0; i < frames; i++)
                {
                    sorted[i] = frameMs[i];
                    total += frameMs[i];
                    cpu += cpuMs != null ? cpuMs[i] : 0;
                }
                Array.Sort(sorted);
                stats.Frames = frames;
                stats.AverageFps = total > 0 ? frames * 1000.0 / total : 0;
                stats.MedianFrameMs = Percentile(sorted, 0.5);
                stats.Low1Fps = SlowestAverageFps(sorted, 0.01);
                stats.Low01Fps = SlowestAverageFps(sorted, 0.001);
                stats.AverageCpuMs = cpu / frames;
                double limit = Math.Max(stats.MedianFrameMs * StutterRatio, stats.MedianFrameMs + StutterMinimumExtraMs);
                for (int i = 0; i < frames; i++) if (frameMs[i] > limit) stats.Stutters++;
            }
            if (latencies > 0 && frequency > 0)
            {
                var total = new List<double>(latencies);
                var delivery = new List<double>(latencies);
                for (int i = 0; i < latencies; i++)
                {
                    if (presented[i] < posted[i] || received[i] < posted[i]) continue;
                    total.Add((presented[i] - posted[i]) * 1000.0 / frequency);
                    delivery.Add((received[i] - posted[i]) * 1000.0 / frequency);
                }
                if (total.Count > 0)
                {
                    double[] t = total.ToArray(), d = delivery.ToArray();
                    Array.Sort(t);
                    Array.Sort(d);
                    stats.LatencySamples = t.Length;
                    stats.LatencyMedianMs = Percentile(t, 0.5);
                    stats.LatencyP95Ms = Percentile(t, 0.95);
                    stats.DeliveryMedianMs = Percentile(d, 0.5);
                }
            }
            return stats;
        }

        // 最慢的那一部分帧的平均帧率 至少取一帧
        internal static double SlowestAverageFps(double[] sortedFrameMs, double share)
        {
            int count = sortedFrameMs.Length;
            if (count == 0) return 0;
            int take = Math.Max(1, (int)Math.Ceiling(count * share));
            double sum = 0;
            for (int i = count - take; i < count; i++) sum += sortedFrameMs[i];
            return sum > 0 ? take * 1000.0 / sum : 0;
        }

        // 线性插值的百分位 输入已排序
        internal static double Percentile(double[] sorted, double p)
        {
            if (sorted.Length == 0) return 0;
            double position = (sorted.Length - 1) * p;
            int low = (int)Math.Floor(position);
            int high = Math.Min(sorted.Length - 1, low + 1);
            return sorted[low] + (sorted[high] - sorted[low]) * (position - low);
        }

        // 同一种状态跑了多次时取中位数 两次就是平均
        internal static double Median(IList<double> values)
        {
            var list = new List<double>();
            foreach (double v in values) if (v >= 0 && !double.IsNaN(v)) list.Add(v);
            if (list.Count == 0) return -1;
            list.Sort();
            return Percentile(list.ToArray(), 0.5);
        }
    }
}
