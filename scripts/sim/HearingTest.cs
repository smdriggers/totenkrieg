using System.Collections.Generic;
using Godot;

/// <summary>--mode=hearing (limit 400): how far gunfire is heard, the chain reaction past that, and its dying down.
/// Woods and villages are taken off the map for the run, so distances are those of open country.</summary>
public partial class Battle
{
    int _hrStage;
    double _hrAt;
    Vector2 _hrMg;
    List<int> _hrIn, _hrOut, _hrFar, _hrLate;

    void AutoHearing()
    {
        Vector2 East(float m, float z = 0f) => _hrMg + new Vector2(m, z);
        if (_hrStage == 0)
        {
            _hrStage = 1; _hrAt = SimTime + 15;
            OcclusionArea.All.Clear();
            Vision.SetEnabled(false);
            Horde.SnagTestClear();
            _hrMg = _tMg.Anchor;
            _tMg.OrderFireAt(East(150f));
        }
        else if (_hrStage == 1 && SimTime >= _hrAt)
        {
            _hrStage = 2; _hrAt = SimTime + 80;
            float range = _tMg.Stats.FireSound.HearingRangeM;
            Check(range > 0f && Sound.BestAt(East(range - 200f).X, _hrMg.Y, out _) != null, $"an MG is heard {range - 200f:F0} m off (range {range:F0} m)");
            Check(Sound.BestAt(East(range + 200f).X, _hrMg.Y, out _) == null, $"and not {range + 200f:F0} m off");
            _hrIn = Horde.TestGroup(East(range - 35f), 10f, 60);      // hear it
            _hrOut = Horde.TestGroup(East(range + 50f), 15f, 60);     // don't, but stand by those who do
            _hrFar = Horde.TestGroup(East(range + 1500f), 15f, 60);   // nowhere near anyone
        }
        else if (_hrStage == 2 && SimTime >= _hrAt)
        {
            _hrStage = 3; _hrAt = SimTime + 90;
            int i = Horde.TestRoused(_hrIn), o = Horde.TestRoused(_hrOut), f = Horde.TestRoused(_hrFar);
            Check(i == _hrIn.Count, $"all within earshot are roused ({i} of {_hrIn.Count})");
            Check(o > _hrOut.Count / 2, $"most of a group just out of earshot is stirred by them ({o} of {_hrOut.Count})");
            Check(f == 0, $"a group 1.5 km beyond is left alone ({f} of {_hrFar.Count})");
            _tMg.CeaseFire();
        }
        else if (_hrStage == 3 && SimTime >= _hrAt)
        {
            _hrStage = 4; _hrAt = SimTime + 30;
            int still = Horde.TestRoused(_hrIn) + Horde.TestRoused(_hrOut);
            Check(still == 0, $"a minute and a half after the last shot nobody is still roused ({still})");
            var at = Horde.PosOf(_hrIn[0]);
            _hrLate = Horde.TestGroup(at + new Vector2(0f, 30f), 10f, 60);
        }
        else if (_hrStage == 4 && SimTime >= _hrAt)
        {
            _hrStage = 5;
            int l = Horde.TestRoused(_hrLate);
            Check(l == 0, $"calmed zombies stir nobody ({l} of {_hrLate.Count})");
            GD.Print($"[Check] hearing done, failures={_tFails}");
            GetTree().Quit();
        }
    }
}

public partial class Horde
{
    /// <summary>--mode=hearing: a knot of zombies at a place; returns their slots.</summary>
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

    /// <summary>--mode=hearing: how many of these have something to go after and are still worked up about it.</summary>
    public int TestRoused(List<int> ids)
    {
        int n = 0;
        foreach (int i in ids) if (Mode[i] != 0 && Agit[i] > 0f) n++;
        return n;
    }
}
