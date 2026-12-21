using Godot;

/// <summary>--mode=rifles: one squad in the open, and then one MG team, shoots at a zombie held at set distances (hits, rounds a minute), then at a crowd that comes for it.</summary>
public partial class Battle
{
    float[] _fDists = { 50f, 100f, 200f, 300f, 400f };
    bool _fMg;      // the squad is done, now the MG team
    int _fZ = -1, _fStep, _fRounds; float _fAmmo; Vector2 _fDir;

    void AutoRifles()
    {
        var u = _fMg ? _tMg : _tSquad; int guns = u.Stats.RatePerSoldier ? u.AliveSoldiers : 1;
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear();
                foreach (var o in Units) o.CeaseFire();
                if (!_fMg) _tMg.PlaceAt(_tMg.Anchor + new Vector2(0f, 1500f), 0f);     // out of the way of the crowd that may overrun the squad
                // the gun is tried alone: idle units would be overrun, and their dead would rise and spoil the count
                if (_fMg) foreach (var o in Units) if (o != u) foreach (var id in o.Ids) Fell(id);
                Check(u.MaxAmmo == u.Stats.MaxAmmo * guns && u.Ammo == u.MaxAmmo, $"{u.UnitName} full: {u.Stats.MaxAmmo:F0} rounds a {(_fMg ? "gun" : "man")} ({u.StoreText})");
                _fDir = ClearWay(u.Anchor); _fAmmo = u.Ammo;
                u.OrderFireAtWill(); Next(); break;
            case 1:     // one distance after another, 60 s each
            {
                var at = u.Anchor + _fDir * _fDists[_fStep];
                if (_fZ < 0) { _fZ = Horde.Spawn(at.X, at.Y); _fRounds = u.RoundsFired; Horde.TestHold(_fZ, at, 1e6f); _hT0 = SimTime; break; }
                Horde.TestHold(_fZ, at);
                if (SimTime < _hT0 + 60) break;
                {
                    int n = u.RoundsFired - _fRounds; double mins = (SimTime - _hT0) / 60.0;
                    float hit = (1e6f - Horde.TestHp(_fZ)) / u.Stats.Damage / Mathf.Max(n, 1), want = Mathf.Min(1f, u.Stats.HitChanceAt(_fDists[_fStep]) * Topography.PlungeScale(u.Anchor, at));     // this ground isn't level
                    Check(n > 0 && Mathf.Abs(hit - want) < 0.05f, $"{_fDists[_fStep]:F0} m: {hit:P0} of {n} rounds hit (expected {want:P0})");
                    if (_fStep == 1) Check(Mathf.Abs(n / mins / guns / u.Stats.ShotsPerMinute - 1.0) < 0.05, $"{n / mins / guns:F1} rounds a minute per {(_fMg ? "gun" : "man")}");
                }
                Horde.Damage(_fZ, 1e9f); Horde.Damage(_fZ, 1e9f); _fZ = -1;     // down, then dead
                if (++_fStep == _fDists.Length) { _fRounds = u.RoundsFired; _tStage = 2; }
                break;
            }
            case 2:     // a crowd, from the edge of the rifles' range
                u.Ammo = u.MaxAmmo;
                for (int k = 0; k < 600; k++)
                {
                    var p = u.Anchor + _fDir * 420f + Vector2.FromAngle(k * 2.4f) * 25f * Mathf.Sqrt(k / 600f);
                    Horde.SpawnDormant(p.X, p.Y, (float)SimTime + 1f, 1f, u.Anchor.X, u.Anchor.Y);
                }
                _fRounds = u.RoundsFired; Next(); break;
            case 3:
                if (Horde.Alive > 1 && SimTime < _hT0 + 400 && u.AliveSoldiers > 0) break;
                Check(u.RoundsFired > _fRounds, $"600 zombies from 420 m: {601 - Horde.Alive} killed in {SimTime - _hT0:F0} s with {u.RoundsFired - _fRounds} rounds, {u.AliveSoldiers} of {u.SoldierCount} soldiers left");
                if (!_fMg) { u.CeaseFire(); _fMg = true; _fStep = 0; _fDists = new[] { 50f, 100f, 300f, 450f, 600f }; _tStage = 0; break; }
                GD.Print($"[Check] rifles done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }

    /// <summary>The direction in which the most of the test distances can be seen and shot at from p.</summary>
    Vector2 ClearWay(Vector2 p)
    {
        Vector2 best = Vector2.Right; int most = -1;
        for (int k = 0; k < 72; k++)
        {
            var d = Vector2.FromAngle(k * Mathf.Tau / 72f); int n = 0;
            foreach (var r in _fDists) { var q = p + d * r; if (Vision.IsVisible(q.X, q.Y) && Vision.ShotClear(p.X, p.Y, q.X, q.Y, out _)) n++; }
            if (n > most) { most = n; best = d; }
        }
        GD.Print($"[Rifles] {most} of {_fDists.Length} distances clear");
        return best;
    }
}

public partial class Horde
{
    /// <summary>Keeps a zombie where it is put; hp above 0 also sets its hit points.</summary>
    public void TestHold(int i, Vector2 at, float hp = 0f) { X[i] = at.X; Z[i] = at.Y; if (hp > 0f) Hp[i] = hp; }
    public float TestHp(int i) => Hp[i];
}
