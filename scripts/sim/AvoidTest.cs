using System.Linq;
using Godot;

/// <summary>
/// --mode=avoid: trucks, distribution teams and runners go round zombies and zombies come after them. Each trip is made twice, first with
/// avoiding switched off, to show that the zombies would have got them.
/// </summary>
public partial class Battle
{
    SupplyTruck _aTruck; SupplyTeam _aTeam; Vector2 _aAt, _aTo; float _aNear, _aFar; SupplyHub _aHub; int _aOut, _aHome, _aHeard;
    bool _aMarch;
    System.Action _aGo;       // the start of the next trip, once the last one's engine noise has died away

    /// <summary>Wounds taken by u, the fallen included.</summary>
    int Hurt(Unit u) => u.Ids.Sum(i => Soldiers.Hits[i]);
    void Heal(Unit u) { foreach (var i in u.Ids) if (Soldiers.Alive[i]) { Soldiers.Hits[i] = 0; if (Soldiers.Infected[i]) { Soldiers.Infected[i] = false; Soldiers.InfectedAlive--; } } }

    /// <summary>u at _aAt with n zombies spread over radius r half way to _aTo.</summary>
    void AvoidSetUp(Unit u, int n, float r, bool off, System.Action go)
    {
        Horde.SnagTestClear(); Heal(u);
        u.PlaceAt(_aAt, Mathf.Pi * 0.5f);
        ZombieAvoider.Off = off; _aNear = float.MaxValue;
        _aGo = () =>
        {
            var mid = (_aAt + _aTo) * 0.5f;
            if (n > 0) Horde.SpawnDisc(new Vector3(mid.X, 0, mid.Y), r, n);
            go();
        };
        Next();
    }

    readonly System.Collections.Generic.List<int> _aList = new();
    float NearestZombie(Vector2 p)
    {
        Horde.GatherNear(p, 300f, int.MaxValue, _aList); float d = 300f;
        foreach (var i in _aList) d = Mathf.Min(d, (Horde.PosOf(i) - p).Length());
        return d;
    }

    /// <summary>A unit of kind T that has lost nobody.</summary>
    T Whole<T>() where T : Unit => Units.OfType<T>().First(x => x.AliveSoldiers == x.SoldierCount);

    void AutoAvoid()
    {
        if (_aGo != null)
        {
            if (SimTime < _hT0 + 5) return;
            var go = _aGo; _aGo = null; _hT0 = SimTime; go();
            return;
        }
        switch (_tStage)
        {
            case 0:
                _aTruck = Units.OfType<SupplyTruck>().First(); _aTeam = Units.OfType<SupplyTeam>().First();
                Horde.SnagTestClear();
                // well away from everybody else, so nothing else draws the zombies
                _aAt = OpenLane(new Vector2(-3600f, -3000f), Vector2.Right, 600f); _aTo = _aAt + new Vector2(500f, 0f);
                GD.Print($"[V] from {_aAt} to {_aTo}");
                // ---- the engine
                _aTruck.PlaceAt(_aAt, 0f); Next(); break;
            case 1:
                if (SimTime < _hT0 + 8) break;
                Check(Sound.BestAt(_aAt.X + 60f, _aAt.Y, out _) == null, "a stopped truck is silent");
                _aTruck.OrderMove(_aTo); Next(); break;
            case 2:
                if (SimTime < _hT0 + 12) break;
                {
                    var t = _aTruck.Anchor; bool near = Sound.BestAt(t.X, t.Y + 200f, out float db) != null;
                    Check(near && Sound.BestAt(t.X, t.Y + 450f, out _) == null, $"a moving one is heard 200 m away ({db:F0} dB), not at 450 m");
                }
                AvoidSetUp(_aTruck, 150, 40f, true, () => _aTruck.OrderMove(_aTo)); break;
            // ---- a truck against a crowd on its road
            case 3: case 4:
                _aNear = Mathf.Min(_aNear, NearestZombie(_aTruck.Anchor));
                _aHeard = Mathf.Max(_aHeard, Horde.Moving);
                if (_aTruck.AliveSoldiers > 0 && !_aTruck.Stopped && SimTime < _hT0 + 300) break;
                if (_tStage == 3)
                {
                    Check(_aNear < 3f, $"not avoiding: the truck drives straight through them (nearest {_aNear:F0} m, {Hurt(_aTruck)} wounds)");
                    _aTruck.PlaceAt(new Vector2(-4900f, 4800f), 0f); _aTruck = Whole<SupplyTruck>();
                    _aHeard = 0; AvoidSetUp(_aTruck, 150, 40f, false, () => _aTruck.OrderMove(_aTo)); break;
                }
                Check((_aTruck.Anchor - _aTo).Length() < 1f && Hurt(_aTruck) == 0, $"avoiding: it gets there unhurt in {SimTime - _hT0:F0} s");
                Check(_aNear > 25f, $"and keeps its distance (nearest {_aNear:F0} m)");
                Check(_aHeard > 75, $"most of them heard or saw it and came after it ({_aHeard} of 150)");
                _aTruck.PlaceAt(new Vector2(-4900f, 4800f), 0f);       // out of their way
                AvoidSetUp(_aTeam, 150, 40f, true, () => _aTeam.OrderMove(_aTo)); break;
            // ---- a team, which is slower than they are
            case 5: case 6:
                _aNear = Mathf.Min(_aNear, NearestZombie(_aTeam.Anchor));
                if (_tStage == 6 && !_aMarch && SimTime >= _hT0 + 40)
                {
                    _aMarch = true; var m = _aTeam.Anchor;
                    Check(Sound.BestAt(m.X, m.Y, out float db) != null && Sound.BestAt(m.X, m.Y + 150f, out _) == null, $"men on foot are heard close by ({db:F0} dB), not 150 m off");
                }
                if (_aTeam.AliveSoldiers > 0 && !_aTeam.Stopped && SimTime < _hT0 + 900) break;
                if (_tStage == 5)
                {
                    Check(Hurt(_aTeam) > 0, $"not avoiding: a team walks into them ({_aTeam.AliveSoldiers} of 6 left)");
                    _aTeam.PlaceAt(new Vector2(-4900f, 4900f), 0f); _aTeam = Whole<SupplyTeam>();
                    AvoidSetUp(_aTeam, 150, 40f, false, () => _aTeam.OrderMove(_aTo)); break;
                }
                Check((_aTeam.Anchor - _aTo).Length() < 1f && Hurt(_aTeam) == 0, $"avoiding: the team gets there unhurt in {SimTime - _hT0:F0} s (nearest {_aNear:F0} m)");
                // ---- they see a team that is standing still, without any noise
                Horde.SnagTestClear(); Horde.SpawnDisc(new Vector3(_aTeam.Anchor.X + 38f, 0, _aTeam.Anchor.Y), 2f, 5); Next(); break;
            case 7:
                if (Horde.Moving + Horde.Fighting < 5 && SimTime < _hT0 + 10) break;
                Check(Horde.Moving + Horde.Fighting >= 5, "zombies 38 m from a team go for it");
                // ---- nowhere to go: the place it is sent to is full of them
                Horde.SnagTestClear(); Heal(_aTeam); _aTeam.PlaceAt(new Vector2(-4900f, 4900f), 0f);
                _aFar = 0f; AvoidSetUp(_aTruck, 0, 0f, false, () => _aTruck.OrderMove(_aTo)); break;
            case 8:
                // kept on the spot: more keep coming as the others wander or go after the truck
                if (_aFar < SimTime) { _aFar = (float)SimTime + 4f; Horde.SnagTestClear(); Horde.SpawnDisc(new Vector3(_aTo.X, 0, _aTo.Y), 30f, 100); }
                _aNear = Mathf.Min(_aNear, NearestZombie(_aTruck.Anchor));
                if (SimTime < _hT0 + 120) break;
                Check(_aTruck.WaitingForZombies && _aTruck.AliveSoldiers == 2 && Hurt(_aTruck) == 0, $"sent into a crowd, a truck waits outside it ({(_aTruck.Anchor - _aTo).Length():F0} m off, nearest {_aNear:F0} m)");
                Horde.SnagTestClear(); Next(); break;
            case 9:
                if (!_aTruck.Stopped && SimTime < _hT0 + 120) break;
                Check((_aTruck.Anchor - _aTo).Length() < 1f && !_aTruck.WaitingForZombies, $"and goes on once they are gone ({SimTime - _hT0:F0} s)");
                // ---- surrounded
                AvoidSetUp(_aTruck, 0, 0f, false, () =>
                {
                    for (int k = 0; k < 40; k++) { var q = _aAt + Vector2.FromAngle(k * Mathf.Tau / 40f) * (k < 4 ? 60f : 40f); Horde.Spawn(q.X, q.Y); }
                    _aTruck.OrderMove(_aTo);
                });
                break;
            case 10:
                if (_aTruck.AliveSoldiers > 0 && !_aTruck.Stopped && SimTime < _hT0 + 200) break;
                Check(_aTruck.AliveSoldiers > 0 && (_aTruck.Anchor - _aTo).Length() < 1f, $"ringed by 40, a truck breaks out ({Hurt(_aTruck)} wounds)");
                // ---- runners
                _aHub = SupplyHub.Create(_aTo); _aHub.Stock = 1000f;
                _aTruck.PlaceAt(new Vector2(-4900f, 4800f), 0f);
                AvoidRunners(true); break;
            case 11: case 12:
                if (_aOut == 0) { _aOut = _tSquad.RunnersOut; if (_aOut > 0) _aHome = _tSquad.AliveSoldiers; break; }
                if (_tSquad.RunnersOut > 0 && SimTime < _hT0 + 600) break;
                {
                    int lost = _aHome - _tSquad.AliveSoldiers;
                    if (_tStage == 11)
                    {
                        Check(lost > 0, $"not avoiding: {lost} of {_aOut} runners lost");
                        AvoidRunners(false); break;
                    }
                    Check(_aOut > 0 && lost == 0 && _tSquad.Ammo > 0f && _tSquad.RunnersOut == 0, $"avoiding: {lost} of {_aOut} runners lost, back after {SimTime - _hT0:F0} s with {_tSquad.StoreText}");
                }
                GD.Print($"[Check] avoid done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }

    void AvoidRunners(bool off)
    {
        // the squad stands well back and holds its fire, as it has nothing to fire
        _aOut = 0; _tSquad.CeaseFire();
        AvoidSetUp(_tSquad, 150, 40f, off, () => _tSquad.Ammo = 0f);
    }
}
