using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 性能台架 启动 进度 取消 记录 与体检页的台架按钮走同一个 BenchRunner
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpBenchTools()
        {
            yield return new McpTool("start_bench",
                "Start Pavise's performance bench: a full-screen first-person arena shootout. With compare=true it runs off, on, on, off "
                + "(Pavise not taking over / taking over) and the record shows the gain in average FPS, 1% low, 0.1% low, stutters and input latency. "
                + "Returns immediately with the estimated duration; poll get_bench_status, then read get_bench_record. The user must not touch the PC while it runs "
                + "(losing focus discards the run). Use it before and after tuning to measure the effect.",
                new McpSchema()
                    .Int("seconds", "Measured seconds per run (default 30).", false, BenchRunner.MinSeconds, BenchRunner.MaxSeconds)
                    .Bool("compare", "true (default) compares Pavise off and on; false runs once in the current state.", false)
                    .Bool("background_load", "true runs a normal-priority CPU load beside the bench (about half of every logical processor) to simulate busy background apps; the PC is sluggish meanwhile. Default false. Records with and without it are not comparable.", false)
                    .Bool("measure_input", "Measure system input latency during the runs (default true).", false),
                false, args =>
                {
                    var plan = new BenchPlan
                    {
                        Seconds = args.IntOr("seconds", 30),
                        Compare = !args.Has("compare") || args.Bool("compare"),
                        BackgroundLoad = args.Has("background_load") && args.Bool("background_load"),
                        MeasureInput = !args.Has("measure_input") || args.Bool("measure_input")
                    };
                    plan.Genres.Add(BenchGenre.Fps);
                    return OnUi(() =>
                    {
                        string failure;
                        if (!TryStartBench(plan, out failure)) throw new McpToolException(failure + ": " + BenchReasonText(failure));
                        return Bench.Snapshot();
                    });
                });

            yield return new McpTool("get_bench_status",
                "Bench state: idle, running (step/steps, current genre, whether Pavise is taking over, elapsed and estimated seconds), completed, failed (with reason) "
                + "or cancelled, plus the id of the record it saved.",
                null, true, args => OnUi(() => Bench.Snapshot()));

            yield return new McpTool("cancel_bench",
                "Cancel the running bench. Nothing is saved for a cancelled bench.",
                null, false, args => OnUi(() => { Bench.Cancel(); return McpOk(); }));

            yield return new McpTool("list_bench_history",
                "Saved bench records, newest first: id, time, Pavise version, mode, status and a one-line summary per genre.",
                new McpSchema().Int("limit", "How many records (default 10, max 30).", false, 1, BenchHistory.MaxRecords), true,
                args =>
                {
                    int limit = args.IntOr("limit", 10);
                    var list = new List<object>();
                    foreach (Dictionary<string, object> record in BenchHistory.Load())
                    {
                        if (list.Count >= limit) break;
                        list.Add(McpMap("id", BenchRecord.Get(record, "id"), "time", BenchRecord.Get(record, "time"), "version", BenchRecord.Get(record, "version"),
                            "status", BenchRecord.Get(record, "status"), "context", BenchRecord.Get(record, "context"), "summary", BenchRecordBrief(record)));
                    }
                    return list;
                });

            yield return new McpTool("get_bench_record",
                "One full bench record: per genre the off and on medians (averageFps, low1Fps, low01Fps, stutters, latencyMedianMs, latencyP95Ms, averageCpuMs), "
                + "the gain in percent, every individual run, the GPU, resolution and the mode at the time. Input latency is the system time from an injected key "
                + "to the presented frame reacting to it; it excludes keyboard, mouse and display latency. Defaults to the newest record.",
                new McpSchema().Str("id", "Record id from list_bench_history (default newest).", false), true,
                args =>
                {
                    string id = args.StrOr("id", null);
                    Dictionary<string, object> record = null;
                    if (id == null) { List<Dictionary<string, object>> all = BenchHistory.Load(); if (all.Count > 0) record = all[0]; }
                    else record = BenchHistory.Find(id);
                    if (record == null) throw new McpToolException(id == null ? "No bench record yet" : "Unknown bench record " + id);
                    return record;
                });
        }
    }
}
