using System;
using System.Collections.Generic;
using System.Linq;

namespace PcsxTizenTv;

/// <summary>
/// Chooses which joydev node owns player ports 0 and 1. Samsung TVs expose silent
/// "Virtual_Gamepad" nodes (js0/js1) before the physical pad (e.g. js3 X-Box 360 pad),
/// so first-come port assignment left the real pad without a port and its held buttons
/// never reached the core. A physical pad that sends a live event outranks virtual or
/// silent nodes; among equals the current port is kept.
/// </summary>
internal static class JoydevPortPlanner
{
    internal readonly struct Candidate
    {
        internal readonly int Player;
        internal readonly bool Virtual;
        internal readonly bool Live;
        internal readonly int Order;
        internal readonly bool Physical;

        internal Candidate(int player, bool isVirtual, bool live, int order, bool mapped = true)
        {
            Player = player;
            Virtual = isVirtual;
            Live = live;
            Order = order;
            Physical = !isVirtual && mapped;
        }
    }

    internal static bool IsVirtualName(string? name) =>
        name != null && name.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0;

    internal static bool SwapFaceButtons(string? name, ushort[]? map) =>
        name != null && (name.Contains("X-Box", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("Xbox", StringComparison.OrdinalIgnoreCase)) &&
        map is { Length: >= 4 } && map[2] == ControllerInputMap.BtnNorth &&
        map[3] == ControllerInputMap.BtnWest;

    private static int Score(Candidate c) => !c.Virtual && c.Live ? 1 : 0;

    /// <summary>Returns the planned player (0, 1 or -1) for each candidate, in input order.</summary>
    internal static int[] Plan(IReadOnlyList<Candidate> devices)
    {
        var result = Enumerable.Repeat(-1, devices.Count).ToArray();
        // Reserve both physical ports before the first event. The read loop runs
        // backwards, so using activity to order these devices can reverse P1/P2.
        var pair = devices.Count(d => d.Physical) >= 2;
        var ranked = Enumerable.Range(0, devices.Count)
            .Where(i => !pair || devices[i].Physical)
            .OrderByDescending(i => pair ? 0 : Score(devices[i]))
            .ThenBy(i => devices[i].Player < 0 ? 2 : devices[i].Player)
            .ThenBy(i => devices[i].Order)
            .ToArray();
        for (var k = 0; k < ranked.Length && k < 2; k++)
            result[ranked[k]] = k;
        return result;
    }
}

