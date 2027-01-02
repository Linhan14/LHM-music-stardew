using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace FloatingLyrics;

/// <summary>Pause the farm clock without changing the game's pause flags or the shared frame time.</summary>
internal sealed class IdleClock : IDisposable
{
    private static IdleClock? current;
    private readonly Harmony harmony;
    private readonly IdleTransition idle;
    private readonly ModConfig config;
    private readonly GameTime pausedFrame = new();

    public IdleClock(string id, IdleTransition idle, ModConfig config, Action<string> warn)
    {
        this.idle = idle;
        this.config = config;
        harmony = new Harmony(id);
        try
        {
            harmony.Patch(AccessTools.Method(typeof(Game1), nameof(Game1.UpdateGameClock)),
                prefix: new HarmonyMethod(typeof(IdleClock), nameof(BeforeClock)));
            current = this;
        }
        catch (Exception error)
        {
            warn($"Idle clock pause unavailable ({error.GetType().Name}). Game time will continue while idle.");
        }
    }

    private static void BeforeClock(ref GameTime __0)
    {
        if (current is not { } clock || !clock.config.PauseGameTimeWhenIdle || !clock.config.EnableIdleMode ||
            !clock.idle.Active || clock.idle.Leaving || !Context.IsWorldReady || !Context.IsMainPlayer ||
            Context.IsSplitScreen || Context.HasRemotePlayers)
            return;

        // UpdateGameClock also calculates outdoor lighting. Run it with zero elapsed
        // time, preserving the partial ten-minute interval and every other update.
        clock.pausedFrame.TotalGameTime = __0.TotalGameTime;
        clock.pausedFrame.IsRunningSlowly = __0.IsRunningSlowly;
        clock.pausedFrame.ElapsedGameTime = TimeSpan.Zero;
        __0 = clock.pausedFrame;
    }

    public void Dispose()
    {
        if (current != this)
            return;
        current = null;
        harmony.Unpatch(AccessTools.Method(typeof(Game1), nameof(Game1.UpdateGameClock)), HarmonyPatchType.Prefix, harmony.Id);
    }
}
