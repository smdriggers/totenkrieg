using Godot;

/// <summary>--mode=command (on level_01): the clock, fatigue, resting and waking, and a truck route between two hubs.</summary>
public partial class Battle
{
    double _cT;
    SupplyHub _cFrom, _cTo;
    SupplyTruck _cTruck;

    void AutoCommand()
    {
        var sq = _tSquad;
        void Then() { _tStage++; _cT = SimTime; }
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                Horde.Stats.SpeedMps = Horde.Stats.WanderSpeedMps = 0f;
                Check(Mathf.Abs(DayNight.Hour - 7f) < 0.5f && DayNight.Light >= 1f, $"the battle opens in daylight ({DayNight.Text})");
                DayNight.StartHour = 23f;
                Check(DayNight.IsNight && DayNight.SightScale < 0.35f && DayNight.ZombieSightScale < 0.45f, $"at night both sides see less ({DayNight.Text})");
                DayNight.StartHour = 12f;
                Then(); break;
            case 1:
                if (SimTime < _cT + 60) break;
                Check(sq.Fatigue > 0.03f && sq.Fatigue < 0.06f, $"an hour standing on duty tires a little ({sq.Fatigue:F3})");
                {
                    float aim = sq.AimScale, pace = sq.PaceScale;
                    sq.Fatigue = 1f;
                    Check(aim == 1f && pace == 1f && sq.AimScale < 0.65f && sq.PaceScale < 0.75f, "a spent company shoots and marches worse");
                }
                sq.OrderFireAtWill(); sq.OrderRest(); _tRounds = sq.RoundsFired;
                Check(sq.Asleep, "ordered to rest, it sleeps");
                Then(); break;
            case 2:
                if (SimTime < _cT + 120) break;
                Check(sq.Fatigue < 0.75f && sq.Asleep, $"two hours' sleep takes some of it away ({sq.Fatigue:F2})");
                Horde.SpawnDisc(new Vector3(sq.Anchor.X + 80f, 0, sq.Anchor.Y), 10f, 40);
                Then(); break;
            case 3:
                if (SimTime < _cT + 2) break;
                Check(!sq.Resting && sq.Waking && sq.RoundsFired == _tRounds, "zombies close by wake it, and it isn't ready at once");
                Then(); break;
            case 4:
                if (SimTime < _cT + Unit.WakeS + 8) break;
                Check(!sq.Waking && sq.RoundsFired > _tRounds, $"then it opens fire (rounds +{sq.RoundsFired - _tRounds})");
                Horde.SnagTestClear(); sq.CeaseFire();
                _cFrom = SupplyHub.Create(sq.Anchor + new Vector2(-150f, -60f)); _cFrom.Stock = 1500f;
                _cTo = SupplyHub.Create(sq.Anchor + new Vector2(150f, -60f));
                _cTruck = (SupplyTruck)Units.Find(u => u is SupplyTruck);
                _cTruck.Cargo = 0f;
                _cTruck.AssignRoute(_cFrom, _cTo);
                Then(); break;
            case 5:
                if (_cTo.Stock < 1499f && SimTime < _cT + 900) break;
                Check(_cTo.Stock >= 1499f && _cFrom.Stock < 1f, $"the truck carries one hub's pile to the other ({_cTo.Stock:N0} there, {_cFrom.Stock:N0} left, {SimTime - _cT:F0} s)");
                _cTo.MoveTo(_cTo.Pos + new Vector2(0f, -60f));
                Check(_cTruck.Source == _cFrom && _cTruck.Hub == _cTo, "moving a hub keeps the route");
                _cFrom.Remove();
                Check(!_cTruck.Working, "removing the source stops it");
                GD.Print($"[Check] command done, failures={_tFails}");
                GetTree().Quit(); Then(); break;
        }
    }
}
