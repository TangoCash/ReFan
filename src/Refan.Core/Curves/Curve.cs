using System.Text.Json.Serialization;

namespace Refan.Core.Curves;

/// <summary>Liefert Werte während der Auswertung eines Ticks.</summary>
public interface ICurveContext
{
    float? GetSensorValue(string sensorId);
    /// <summary>Wert einer anderen Kurve (für Mix-Kurven), zyklussicher.</summary>
    float? GetCurveValue(string curveId);
    /// <summary>Sekunden seit dem letzten Tick.</summary>
    double DeltaSeconds { get; }
}

/// <summary>Eine Kurve berechnet aus Eingaben einen Lüfterwert in Prozent (0–100).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(GraphCurve), "graph")]
[JsonDerivedType(typeof(FlatCurve), "flat")]
[JsonDerivedType(typeof(MixCurve), "mix")]
public abstract class Curve
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Kurve";

    /// <summary>Gibt null zurück, wenn die Eingabe fehlt – die Engine fährt dann auf 100 %.</summary>
    public abstract float? Compute(ICurveContext ctx);
}

public sealed class FlatCurve : Curve
{
    public float Value { get; set; } = 50;

    public override float? Compute(ICurveContext ctx) => Math.Clamp(Value, 0, 100);
}

public enum MixFunction { Max, Min, Average, Sum }

public sealed class MixCurve : Curve
{
    public MixFunction Function { get; set; } = MixFunction.Max;
    public List<string> CurveIds { get; set; } = [];

    public override float? Compute(ICurveContext ctx)
    {
        var values = new List<float>();
        foreach (var id in CurveIds)
        {
            var v = ctx.GetCurveValue(id);
            if (v is null) return null; // fehlende Eingabe -> Failsafe
            values.Add(v.Value);
        }
        if (values.Count == 0) return null;

        float r = Function switch
        {
            MixFunction.Max => values.Max(),
            MixFunction.Min => values.Min(),
            MixFunction.Average => values.Average(),
            MixFunction.Sum => values.Sum(),
            _ => values.Max(),
        };
        return Math.Clamp(r, 0, 100);
    }
}
