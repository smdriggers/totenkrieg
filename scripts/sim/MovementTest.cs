using System.Collections.Generic;
using Godot;

/// <summary>--mode=movement (limit 300, run at --scale=4 so the path is sampled finely): zombies drawn to a noise in empty country keep apart, close on a wide front, weave as they
/// walk and change pace. Slopes don't slow them for the run, so what is measured is the gait itself.</summary>
public partial class Battle
{
    int _mvStage, _mvLone;
    double _mvT0, _mvNext;
    Vector2 _mvNoise;
    List<int> _mvCrowd, _mvFront;
    readonly List<(double t, Vector2 p)> _mvPath = new();

    void AutoMovement()
    {
        if (_mvStage == 0)
        {
            _mvStage = 1; _mvT0 = SimTime;
            OcclusionArea.All.Clear();
            Vision.SetEnabled(false);
            Horde.SnagTestClear();
            Horde.Stats.UphillPenalty = 0f;
            _mvNoise = new Vector2(2000f, 3000f);
            Sound.Begin(new Vector3(_mvNoise.X, 0, _mvNoise.Y), _tMg.Stats.FireSound, 1);
            _mvCrowd = Horde.TestGroup(_mvNoise + new Vector2(-70f, 0f), 30f, 1500);
            _mvFront = Horde.TestGroup(_mvNoise + new Vector2(800f, 0f), 20f, 600);
            _mvLone = Horde.TestGroup(_mvNoise + new Vector2(0f, 700f), 0f, 1)[0];
            return;
        }
        if (_mvStage != 1) return;
        if (SimTime >= _mvNext) { _mvNext = SimTime + 0.5; _mvPath.Add((SimTime, Horde.PosOf(_mvLone))); }
        if (SimTime < _mvT0 + 140) return;
        _mvStage = 2;

        // 1. nobody standing inside anybody
        var at = _mvCrowd.ConvertAll(i => Horde.PosOf(i));
        int close = 0;
        for (int a = 0; a < at.Count; a++)
            for (int b = 0; b < at.Count; b++)
                if (a != b && at[a].DistanceSquaredTo(at[b]) < 0.35f * 0.35f) { close++; break; }
        Check(close < at.Count / 10, $"1,500 zombies at one noise keep apart ({close} have another within 0.35 m)");

        // 2. a knot 40 m across spreads over a front on the way in (its way in runs along x, so the front is measured along z)
        double mean = 0, var = 0;
        foreach (int i in _mvFront) mean += Horde.PosOf(i).Y;
        mean /= _mvFront.Count;
        foreach (int i in _mvFront) { double e = Horde.PosOf(i).Y - mean; var += e * e; }
        double wide = System.Math.Sqrt(var / _mvFront.Count);
        Check(wide > 30, $"a knot of 600 closes on a wide front (spread {wide:F0} m either side; it started at about 10)");

        // 3. weaving: the heading swings either side of the way there
        double sq = 0; int n = 0;
        float minSpeed = float.MaxValue, maxSpeed = 0f;
        for (int k = 2; k < _mvPath.Count; k++)
        {
            var step = _mvPath[k].p - _mvPath[k - 2].p;
            float off = step.AngleTo(_mvNoise - _mvPath[k - 2].p);
            sq += off * off; n++;
        }
        double swing = Mathf.RadToDeg((float)System.Math.Sqrt(sq / n));
        Check(swing > 8 && swing < 45, $"a lone walker weaves ({swing:F0} degrees off the straight way, typically)");

        // 4. pace over successive 8 s stretches
        for (int k = 0, j = 0; k < _mvPath.Count; k++)
        {
            if (_mvPath[k].t - _mvPath[j].t < 8) continue;
            float walked = 0f;
            for (int m = j + 1; m <= k; m++) walked += _mvPath[m].p.DistanceTo(_mvPath[m - 1].p);
            float v = walked / (float)(_mvPath[k].t - _mvPath[j].t);
            minSpeed = Mathf.Min(minSpeed, v); maxSpeed = Mathf.Max(maxSpeed, v); j = k;
        }
        Check(maxSpeed > minSpeed * 1.4f, $"and presses on and hangs back ({minSpeed:F1} to {maxSpeed:F1} m/s)");
        float gone = 700f - Horde.PosOf(_mvLone).DistanceTo(_mvNoise);
        Check(gone > 180f, $"while still getting there ({gone:F0} m of the way in 140 s)");
        GD.Print($"[Check] movement done, failures={_tFails}");
        GetTree().Quit();
    }
}

public partial class Horde
{
    /// <summary>--mode=movement: a knot of zombies at a place; returns their slots.</summary>
    public List<int> TestGroup(Vector2 c, float radius, int count)
    {
        var ids = new List<int>();
        for (int k = 0; k < count; k++)
        {
            float a = Rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(Rng.Randf()) * radius;
            ids.Add(Spawn(c.X + Mathf.Cos(a) * r, c.Y + Mathf.Sin(a) * r));
        }
        return ids;
    }
}
