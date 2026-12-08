using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    // 把一次台架的各次运行整理成一条记录 同一类型同一状态跑了几次就取中位数
    // 提升按 (开 - 关) / 关 计算 延迟越低越好 所以延迟的提升是 (关 - 开) / 关
    internal static class BenchRecord
    {
        internal static readonly string[] Metrics = { "averageFps", "low1Fps", "low01Fps", "stutters", "latencyMedianMs", "latencyP95Ms", "averageCpuMs" };

        // 提升不到这个比例时界面标成差异不明显 同一台机器连跑两次也会差几个百分点
        internal const double NoticeablePercent = 3.0;

        internal static Dictionary<string, object> Build(BenchPlan plan, Dictionary<string, object> context, List<Dictionary<string, object>> runs, string failure)
        {
            var record = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "id", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) },
                { "time", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) },
                { "version", App.Version },
                { "status", failure == null ? "completed" : "failed" },
                { "reason", failure },
                { "compare", plan.Compare },
                { "seconds", plan.Seconds },
                { "measureInput", plan.MeasureInput },
                { "headless", plan.Headless },
                { "backgroundLoad", plan.BackgroundLoad },
                { "context", context ?? new Dictionary<string, object>(StringComparer.Ordinal) }
            };
            foreach (Dictionary<string, object> run in runs)
            {
                if (!Equals(run["status"], "ok") && !Equals(run["status"], "takeover-failed") && !Equals(run["status"], "game-running")) continue;
                record["adapter"] = Get(run, "adapter");
                record["width"] = Get(run, "width");
                record["height"] = Get(run, "height");
                record["tearing"] = Get(run, "tearing");
                break;
            }
            var genres = new List<object>();
            foreach (BenchGenre genre in plan.Genres)
            {
                string key = BenchHost.Key(genre);
                var off = Summarize(runs, key, false);
                var on = Summarize(runs, key, true);
                if (off == null && on == null) continue;
                var entry = new Dictionary<string, object>(StringComparer.Ordinal) { { "genre", key }, { "off", off }, { "on", on } };
                if (off != null && on != null) entry["gain"] = Gain(off, on);
                genres.Add(entry);
            }
            record["genres"] = genres;
            var list = new List<object>(runs.Count);
            foreach (Dictionary<string, object> run in runs) list.Add(run);
            record["runs"] = list;
            return record;
        }

        // 只统计成功的运行 没有成功的返回 null
        internal static Dictionary<string, object> Summarize(List<Dictionary<string, object>> runs, string genre, bool takeover)
        {
            var picked = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> run in runs)
                if (Equals(run["status"], "ok") && Equals(Get(run, "genre"), genre) && Equals(Get(run, "takeover"), takeover)) picked.Add(run);
            if (picked.Count == 0) return null;
            var summary = new Dictionary<string, object>(StringComparer.Ordinal) { { "runs", picked.Count } };
            foreach (string metric in Metrics)
            {
                var values = new List<double>();
                foreach (Dictionary<string, object> run in picked)
                {
                    double value;
                    if (TryNumber(Get(run, metric), out value)) values.Add(value);
                }
                double median = BenchStats.Median(values);
                summary[metric] = median < 0 ? -1 : Math.Round(median, 2);
            }
            return summary;
        }

        internal static Dictionary<string, object> Gain(Dictionary<string, object> off, Dictionary<string, object> on)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "averageFpsPercent", Percent(off, on, "averageFps", true) },
                { "low1FpsPercent", Percent(off, on, "low1Fps", true) },
                { "low01FpsPercent", Percent(off, on, "low01Fps", true) },
                { "latencyMedianPercent", Percent(off, on, "latencyMedianMs", false) }
            };
        }

        // 算不出时返回 null
        internal static object Percent(Dictionary<string, object> off, Dictionary<string, object> on, string metric, bool higherIsBetter)
        {
            double before, after;
            if (!TryNumber(Get(off, metric), out before) || !TryNumber(Get(on, metric), out after) || before <= 0 || after < 0) return null;
            double change = higherIsBetter ? (after - before) / before : (before - after) / before;
            return Math.Round(change * 100.0, 1);
        }

        internal static object Get(Dictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        internal static bool TryNumber(object value, out double number)
        {
            if (value is double) { number = (double)value; return true; }
            if (value is int) { number = (int)value; return true; }
            if (value is long) { number = (long)value; return true; }
            if (value is float) { number = (float)value; return true; }
            number = 0;
            return false;
        }
    }
}
