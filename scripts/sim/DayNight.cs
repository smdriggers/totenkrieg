using Godot;

/// <summary>
/// The clock. A whole day and night takes 24 minutes at normal speed (one game hour a minute). Night shortens how far soldiers
/// see and how close a zombie must be to spot a man. All numbers PLACEHOLDER except the length of the day, which the designer set.
/// </summary>
public static class DayNight
{
    public const float SecondsPerHour = 60f;
    public const float BattleStartHour = 7f;
    const float DawnFrom = 5f, DawnTo = 7f, DuskFrom = 18f, DuskTo = 20f;
    const float NightSight = 0.3f, NightZombieSight = 0.4f;

    /// <summary>Off in the older scripted checks, which are written for broad daylight.</summary>
    public static bool Enabled = true;
    public static float StartHour = BattleStartHour;

    static double Hours => (Enabled ? Battle.I?.SimTime ?? 0 : 0) / SecondsPerHour + (Enabled ? StartHour : 12f);
    public static float Hour => (float)(Hours % 24.0);
    public static int Day => 1 + (int)((Hours - BattleStartHour) / 24.0);

    /// <summary>0 = full night, 1 = full day.</summary>
    public static float Light
    {
        get
        {
            float h = Hour;
            if (h < DawnFrom || h >= DuskTo) return 0f;
            if (h < DawnTo) return (h - DawnFrom) / (DawnTo - DawnFrom);
            return h < DuskFrom ? 1f : 1f - (h - DuskFrom) / (DuskTo - DuskFrom);
        }
    }

    public static bool IsNight => Light < 0.5f;
    public static float SightScale => Mathf.Lerp(NightSight, 1f, Light);
    public static float ZombieSightScale => Mathf.Lerp(NightZombieSight, 1f, Light);

    public static string Text
    {
        get
        {
            float h = Hour, l = Light;
            string part = l <= 0f ? "night" : l >= 1f ? "day" : h < 12f ? "dawn" : "dusk";
            return $"Day {Day}  {(int)h:00}:{(int)(h % 1f * 60f):00} ({part})";
        }
    }
}
