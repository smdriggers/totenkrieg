using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Men who have gone down but may yet be saved. An infected one turns where he lies after a minute; an uninfected one dies after five,
/// unless stretcher-bearers get him to a forward hospital. There an infected man is put down and an uninfected one healed, in four
/// minutes, and sent back to his unit.
/// </summary>
public class Casualties
{
    public const float OutrightShare = 0.4f;    // PLACEHOLDER: of the men who go down, how many are simply dead
    public const float InfectedShare = 0.5f;    // of the rest
    public const float TurnsS = 60f, DiesS = 300f, HealS = 240f;

    public class Man
    {
        public int Id;
        public Vector2 At;
        public bool Infected, Carried, Claimed;
        public float Left;              // seconds before he turns or dies; in a ward, before he is healed
        public Ambulance Ward;          // the hospital healing him
        public bool Paid;               // it has had the supplies to treat him; until then he waits
        public bool Gone;               // no longer a casualty, however it ended
    }

    public readonly List<Man> All = new();
    public int Healed, Euthanized, Turned, Died;

    /// <summary>Uninfected men who may still come back.</summary>
    public int Saveable => All.Count(m => !m.Infected);

    public Man Add(int id, Vector2 at, bool infected)
    {
        var m = new Man { Id = id, At = at, Infected = infected, Left = infected ? TurnsS : DiesS };
        All.Add(m);
        return m;
    }

    public void Forget(int id)
    {
        foreach (var m in All) if (m.Id == id) m.Gone = true;
        All.RemoveAll(m => m.Gone);
    }

    /// <summary>A bearer party has brought him in.</summary>
    public void Admit(Man m, Ambulance ward)
    {
        if (m.Infected) { ward.Spend(Ambulance.PutDownCost); m.Gone = true; Euthanized++; return; }     // done even with nothing left
        m.Ward = ward; m.Carried = false; m.Left = HealS;
    }

    /// <summary>A shell at p, radius r: each man lying (or being carried) there, or in a hospital standing there, may be killed.</summary>
    public void Shell(Vector2 p, float r, float chance, RandomNumberGenerator rng)
    {
        foreach (var m in All)
        {
            var at = m.Ward != null && GodotObject.IsInstanceValid(m.Ward) ? m.Ward.Anchor : m.At;
            if (m.Gone || at.DistanceTo(p) > r || rng.Randf() >= chance) continue;
            m.Gone = true; Died++;
            Relief.AddPile(at.X, at.Y);
        }
        All.RemoveAll(m => m.Gone);
    }

    public void Step(float dt, SoldierPool pool, Horde horde)
    {
        for (int i = All.Count - 1; i >= 0; i--)
        {
            var m = All[i];
            if (!m.Gone)
            {
                if (m.Ward != null && (!GodotObject.IsInstanceValid(m.Ward) || m.Ward.AliveSoldiers == 0)) { m.Gone = true; Died++; }
                else if (m.Ward != null && !m.Paid && !(m.Paid = m.Ward.Spend(Ambulance.HealCost))) { }
                else if ((m.Left -= dt) <= 0f)
                {
                    m.Gone = true;
                    if (m.Ward != null) { pool.Revive(m.Id, m.Ward.Anchor); Healed++; }
                    else if (m.Infected) { horde.Spawn(m.At.X, m.At.Y); pool.TurnedTotal++; Turned++; }
                    else { Relief.AddPile(m.At.X, m.At.Y); Died++; }
                }
            }
            if (m.Gone) All.RemoveAt(i);
        }
    }
}
