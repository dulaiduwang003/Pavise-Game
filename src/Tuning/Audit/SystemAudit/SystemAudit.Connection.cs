namespace PaviseApp
{
    internal static partial class SystemAudit
    {
        internal static void BuildGpuConnection(AuditReport report, GpuConnectionState connection)
        {
            if (connection == null || connection.Route == GpuDisplayRoute.Unknown) return;
            bool wrongPort = connection.Route == GpuDisplayRoute.Integrated;
            string note = wrongPort ? Lang.F("audit.display.port.fix", connection.DiscreteGpu)
                : Lang.T(connection.Route == GpuDisplayRoute.Discrete ? "audit.display.port.ok" : "audit.display.port.laptop");
            report.Machine.Add(new AuditRow
            {
                Name = Lang.T("audit.display.port"),
                Value = connection.DisplayGpu,
                Note = note,
                Evidence = wrongPort ? EvMechanism : EvMeasuredLocal,
                Warn = wrongPort
            });
            if (!wrongPort) return;
            report.Verdicts.Add(new AuditRow
            {
                Name = Lang.T("audit.display.port"),
                Value = Lang.T("t.systemauditverdicts.2"),
                Note = note,
                Evidence = EvMechanism,
                Warn = true
            });
        }
    }
}
