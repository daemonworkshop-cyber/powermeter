using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public static class DiagnosticsEndpoints
{
    public static IEndpointRouteBuilder MapDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/diagnostics/gpio", (GpioDiagnosticsService gpio) =>
        {
            var snapshot = gpio.Read();
            return Results.Ok(new
            {
                available = snapshot.Available,
                source = snapshot.Source,
                error = snapshot.Error,
                capturedAt = snapshot.CapturedAt,
                pinCount = snapshot.Pins.Count,
                pins = snapshot.Pins.Select(pin => new
                {
                    bcm = pin.Bcm,
                    function = pin.Function,
                    mode = pin.ModeText,
                    pull = pin.Pull,
                    drive = pin.Drive,
                    level = pin.Level,
                    high = pin.IsHigh,
                    comment = pin.Comment
                })
            });
        });

        return app;
    }
}
