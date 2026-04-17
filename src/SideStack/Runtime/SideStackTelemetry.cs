using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace SideStack.Runtime;

public static class SideStackTelemetry
{
    public static readonly ActivitySource ActivitySource = new("SideStack");

    public static readonly Meter Meter = new("SideStack");

    public static readonly Counter<long> ForwardedRequestCounter =
        Meter.CreateCounter<long>("sidestack.forwarded_requests");

    public static readonly Counter<long> ForwardingFailureCounter =
        Meter.CreateCounter<long>("sidestack.forwarding_failures");

    public static readonly Counter<long> InitializationFailureCounter =
        Meter.CreateCounter<long>("sidestack.initialization_failures");

    public static readonly Histogram<double> ForwardingDurationMilliseconds =
        Meter.CreateHistogram<double>("sidestack.forwarding_duration_ms");
}
