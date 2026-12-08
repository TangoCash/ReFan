using System.Text.Json.Serialization;

namespace Refan.Core.Curves;

public readonly record struct CurvePoint(float Temperature, float Percent);

/// <summary>Temperatur → Prozent über frei setzbare Stützpunkte, linear interpoliert.</summary>
public sealed class GraphCurve : Curve
{
    public string? SensorId { get; set; }

    /// <summary>Wird bei Änderungen komplett ersetzt (thread-sicherer Referenztausch).</summary>
    public List<CurvePoint> Points { get; set; } =
    [
        new(30, 30), new(50, 40), new(70, 80), new(80, 100),
    ];

    /// <summary>Temperatur muss sich um mindestens so viele °C ändern, bevor neu berechnet wird.</summary>
    public float Hysteresis { get; set; } = 2;

    /// <summary>Glättung in Sekunden (Zeitkonstante); 0 = sofort.</summary>
    public float ResponseTime { get; set; } = 3;

    [JsonIgnore] public float? LastTemperature { get; private set; }
    [JsonIgnore] public float? EffectiveTemperature => _hystTemp;

    private float? _hystTemp;
    private float? _output;

    public override float? Compute(ICurveContext ctx)
    {
        var temp = SensorId is null ? null : ctx.GetSensorValue(SensorId);
        LastTemperature = temp;
        if (temp is null)
        {
            _hystTemp = null;
            _output = null;
            return null;
        }

        if (_hystTemp is null || Math.Abs(temp.Value - _hystTemp.Value) >= Hysteresis)
            _hystTemp = temp;

        float target = Interpolate(Points, _hystTemp.Value);

        if (_output is null || ResponseTime <= 0 || target >= _output + 20)
        {
            // Bei starkem Anstieg sofort reagieren, sonst glätten.
            _output = target;
        }
        else
        {
            double alpha = 1 - Math.Exp(-ctx.DeltaSeconds / ResponseTime);
            _output += (float)((target - _output.Value) * alpha);
        }
        return _output;
    }

    /// <summary>Linear zwischen Punkten interpolieren; außerhalb wird auf den Randwert geklemmt.</summary>
    public static float Interpolate(IReadOnlyList<CurvePoint> points, float temperature)
    {
        if (points.Count == 0) return 100;
        var sorted = points.OrderBy(p => p.Temperature).ToArray();
        if (temperature <= sorted[0].Temperature) return Math.Clamp(sorted[0].Percent, 0, 100);
        if (temperature >= sorted[^1].Temperature) return Math.Clamp(sorted[^1].Percent, 0, 100);

        for (int i = 1; i < sorted.Length; i++)
        {
            var a = sorted[i - 1];
            var b = sorted[i];
            if (temperature <= b.Temperature)
            {
                float span = b.Temperature - a.Temperature;
                float f = span <= 0 ? 1 : (temperature - a.Temperature) / span;
                return Math.Clamp(a.Percent + f * (b.Percent - a.Percent), 0, 100);
            }
        }
        return Math.Clamp(sorted[^1].Percent, 0, 100);
    }
}
