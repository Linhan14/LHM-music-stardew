using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private readonly Func<SButton, SButton, bool> saveShortcuts;
    private Shortcut shortcutFocus;
    private Shortcut? editingShortcut;
    private string? shortcutNotice;
    private Rectangle shortcutHint;
    private Rectangle playerShortcutRow;
    private Rectangle cinematicShortcutRow;
    private Rectangle resetShortcuts;

    public bool TryCaptureShortcut(SButton button)
    {
        // Leave left clicks available for switching rows or leaving settings.
        if (editingShortcut is not { } target || button == SButton.MouseLeft)
            return false;

        if (button is SButton.Escape or SButton.MouseRight)
            CancelShortcutEdit();
        else if (button is SButton.F4 or SButton.None)
            shortcutNotice = "shortcuts.reserved";
        else if (button == (target == Shortcut.Player ? config.CinematicModeKey : config.OpenMenuKey))
            shortcutNotice = "shortcuts.conflict";
        else if (target == Shortcut.Player)
            ApplyShortcuts(button, config.CinematicModeKey);
        else
            ApplyShortcuts(config.OpenMenuKey, button);
        return true;
    }

    private void ApplyShortcuts(SButton player, SButton cinematic)
    {
        editingShortcut = null;
        shortcutNotice = saveShortcuts(player, cinematic) ? "shortcuts.saved" : "shortcuts.save-failed";
    }

    private void CancelShortcutEdit()
    {
        editingShortcut = null;
        shortcutNotice = null;
    }

    private void BeginShortcutEdit(Shortcut target)
    {
        shortcutFocus = target;
        editingShortcut = editingShortcut == target ? null : target;
        shortcutNotice = null;
    }

    private void ClickShortcuts(int x, int y)
    {
        if (resetShortcuts.Contains(x, y))
            ApplyShortcuts(ModConfig.DefaultOpenMenuKey, ModConfig.DefaultCinematicModeKey);
        else if (playerShortcutRow.Contains(x, y))
            BeginShortcutEdit(Shortcut.Player);
        else if (cinematicShortcutRow.Contains(x, y))
            BeginShortcutEdit(Shortcut.Cinematic);
    }

    private void DrawShortcuts(SpriteBatch b)
    {
        string message = shortcutNotice ?? (editingShortcut.HasValue ? "shortcuts.capture" : "shortcuts.hint");
        Color color = shortcutNotice is null ? MutedInk : shortcutNotice == "shortcuts.saved" ? AccentHover : ErrorInk;
        DrawLabel(b, T(message), shortcutHint, color, 0.84f, shrinkToFit: true);
        DrawShortcutRow(b, playerShortcutRow, T("shortcuts.player"), config.OpenMenuKey, Shortcut.Player);
        DrawShortcutRow(b, cinematicShortcutRow, T("nav.cinematic"), config.CinematicModeKey, Shortcut.Cinematic);
        DrawButton(b, resetShortcuts, T("shortcuts.reset"), true);
    }

    private void DrawShortcutRow(SpriteBatch b, Rectangle row, string label, SButton button, Shortcut target)
    {
        bool editing = editingShortcut == target;
        bool focused = settingsGroup == SettingsGroup.Shortcuts && shortcutFocus == target;
        FillRounded(b, row, focused || row.Contains(hover) ? PlayingBackground : HoverBackground, 8);
        int keyWidth = Math.Min(158, row.Width * 45 / 100);
        var key = new Rectangle(row.Right - keyWidth - 4, row.Y + 4, keyWidth, row.Height - 8);
        var name = new Rectangle(row.X + 12, row.Y, key.X - row.X - 18, row.Height);
        DrawLabel(b, label, name, Ink, 0.90f, shrinkToFit: true);
        string value = editing ? T("shortcuts.waiting") : button == SButton.None ? T("shortcuts.none") : button.ToString();
        DrawSettingChoice(b, key, value, selected: editing);
    }

    private enum Shortcut { Player, Cinematic }
}
