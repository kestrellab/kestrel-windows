using Kestrel.Controller;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// The player's button layout (Settings → Controls, controls.json) carried into the hosted emulators' own input
/// settings before they start, so a change made once applies to every console (PLAN B3). Only the buttons the
/// player moved are written; an emulator otherwise keeps its own standard layout.
public static class HostedControls
{
    /// Lichii's NativeButton indices (src/common/settings_input.h at the pinned revision), by retro id.
    private static int? LichiiButton(int retro) => retro switch
    {
        ControllerManager.RetroA => 0,
        ControllerManager.RetroB => 1,
        ControllerManager.RetroX => 2,
        ControllerManager.RetroY => 3,
        ControllerManager.RetroL3 => 4,
        ControllerManager.RetroR3 => 5,
        ControllerManager.RetroL => 6,
        ControllerManager.RetroR => 7,
        ControllerManager.RetroL2 => 8,
        ControllerManager.RetroR2 => 9,
        ControllerManager.RetroStart => 10,
        ControllerManager.RetroSelect => 11,
        _ => null,
    };

    /// KESTREL_PADMAP for Lichii (patch lichii-0001): "target=source,..." in NativeButton indices, where source is the
    /// button the auto-map put the player's physical button on (-1: nothing presses the target). Null when the player
    /// kept the standard layout.
    public static string? LichiiPadMap(ControlProfiles profiles, GameSystem system, Guid? game = null)
    {
        if (!profiles.IsChanged(system, game)) return null;
        var targets = new Dictionary<int, int>(); // Lichii target to Lichii source
        var touched = new HashSet<int>();
        foreach (var source in ControlMappings.Sources)
        {
            var standard = source.StandardTarget(system);
            var chosen = profiles.Target(system, source, game);
            if (standard == chosen) continue;
            if (standard is int was && LichiiButton(was) is int freed) touched.Add(freed);
            if (chosen is int now && LichiiButton(now) is int target && LichiiButton(source.RawBit()) is int from)
            {
                touched.Add(target);
                targets.TryAdd(target, from);
            }
        }
        // A button the player only moved away from is left with nothing on it, unless another button now presses it.
        // Buttons nobody changed keep the auto-map's binding.
        var pairs = touched.OrderBy(t => t).Select(t => $"{t}={(targets.TryGetValue(t, out var from) ? from : -1)}").ToList();
        return pairs.Count == 0 ? null : string.Join(',', pairs);
    }
}
