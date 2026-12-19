using Godot;

/// <summary>Numbers shared by every forward supply hub, including the ones placed during play. Edit data/supply_settings.tres. All PLACEHOLDER.</summary>
[Tool, GlobalClass]
public partial class SupplySettings : Resource
{
    /// <summary>Trucks and teams stopped this close to a hub can unload onto it or load from it.</summary>
    [Export] public float HubReachM { get; set; } = 30f;
    /// <summary>The hub's area: its distribution teams look after units with a soldier this close to it.</summary>
    [Export] public float ServiceRadiusM { get; set; } = 400f;
    /// <summary>Supply points a distribution team loads per second from a hub.</summary>
    [Export] public float PickupPerS { get; set; } = 500f;
    /// <summary>Supplies dropped, or a hub placed, this close to an existing hub go to that hub instead of starting a new one.</summary>
    [Export] public float MergeM { get; set; } = 25f;
    /// <summary>A unit that is completely out of ammunition sends this share of its men to the nearest hub...</summary>
    [Export] public float RunnerShare { get; set; } = 1f / 3f;
    /// <summary>...up to this many.</summary>
    [Export] public int RunnerMax { get; set; } = 12;
    /// <summary>How fast runners go.</summary>
    [Export] public float RunnerSpeedMps { get; set; } = 4f;
    /// <summary>How many supply points each crate drawn on a pile stands for.</summary>
    [Export] public float PointsPerCrate { get; set; } = 2500f;
}
