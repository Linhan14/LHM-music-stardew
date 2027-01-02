using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private readonly TogetherSession? together;
    private bool togetherOpen;
    private TogetherPeer[] togetherPeers = Array.Empty<TogetherPeer>();
    private int togetherIndex;
    private long refreshPeersAt;
    private Rectangle togetherButton;
    private Rectangle togetherBox;
    private Rectangle togetherName;
    private Rectangle togetherPrev;
    private Rectangle togetherNext;
    private Rectangle togetherAction;
    private Rectangle togetherBack;
    private Rectangle togetherClose;
    private bool TogetherVisible => together is not null && ShowSidebar && TogetherMessage.Supports(config.Provider);

    private void LayoutTogether()
    {
        // Between next-track and the brass divider, above the time readout.
        togetherButton = gardenMode ? WoodRect(740, 505, 94, 44) :
            new Rectangle(nextTrack.Right + 4, nextTrack.Y + 3,
                nowPlaying.Height > 92 ? 86 : Math.Min(94, Math.Min(totalTime.Right, volumeButton.X) - nextTrack.Right - 6),
                nextTrack.Height - 6);
        int w = Math.Min(Stage.Width, Math.Min(panel.Width - 16, panel.Height * 3 / 2));
        int h = Math.Min(panel.Height - 12, Math.Max(246, w * Stage.Height / Stage.Width));
        // Keep the source key in view below the rising stage wherever possible.
        togetherBox = new Rectangle(panel.Center.X - w / 2, panel.Y + Math.Max(6, (panel.Height - h) / 4), w, h);
        int cx = togetherBox.Center.X;
        int key = Math.Max(30, h * 11 / 100);
        int gap = Math.Max(5, w / 70);
        int inset = Math.Max(12, h / 16);
        togetherClose = new Rectangle(togetherBox.Right - inset - key, togetherBox.Y + inset, key, key);
        int name = Math.Min(w - 2 * (key + inset + gap), Math.Max(222, w / 2));
        togetherName = new Rectangle(cx - name / 2, togetherBox.Y + h * 47 / 100, name, Math.Max(34, h * 13 / 100));
        togetherPrev = new Rectangle(togetherName.Left - key - gap, togetherName.Center.Y - key / 2, key, key);
        togetherNext = new Rectangle(togetherName.Right + gap, togetherPrev.Y, key, key);
        int button = Math.Min((w - 2 * inset - gap) / 2, Math.Max(112, w / 5));
        togetherAction = new Rectangle(cx - button - gap / 2, togetherBox.Y + h * 78 / 100, button, Math.Max(34, h / 8));
        togetherBack = new Rectangle(togetherAction.Right + gap, togetherAction.Y, button, togetherAction.Height);
    }

    private void OpenTogether()
    {
        ReleaseSearchFocus();
        queueOpen = false;
        dragPosition = null;
        togetherOpen = true;
        togetherTime = 0;
        refreshPeersAt = 0;
        RefreshTogetherPeers();
    }

    private void RefreshTogetherPeers()
    {
        if (together!.Role != TogetherRole.Idle || Environment.TickCount64 < refreshPeersAt)
            return;
        refreshPeersAt = Environment.TickCount64 + 1000;
        long? old = togetherPeers.ElementAtOrDefault(togetherIndex)?.Id;
        togetherPeers = together.Peers().OrderBy(p => p.Name).ThenBy(p => p.Id).ToArray();
        togetherIndex = Math.Max(0, Array.FindIndex(togetherPeers, p => p.Id == old));
    }

    private void SelectPeer(int step)
    {
        if (together!.Role == TogetherRole.Idle && togetherPeers.Length > 1)
            togetherIndex = (togetherIndex + step + togetherPeers.Length) % togetherPeers.Length;
    }

    private void UseTogetherAction()
    {
        switch (together!.Role)
        {
            case TogetherRole.Idle:
                if (together.CanInvite && togetherPeers.Length > 0)
                    together.Invite(togetherPeers[togetherIndex]);
                return;
            case TogetherRole.Invited:
                if (!together.CanAccept)
                    return;
                together.Accept();
                break;
            default:
                together.Leave();
                break;
        }
        togetherOpen = false;
    }

    private void ClickTogether(int x, int y)
    {
        // A second click during construction may skip it, never send an invitation.
        if (togetherClose.Contains(x, y) || !togetherBox.Contains(x, y) && !togetherButton.Contains(x, y))
            togetherOpen = false;
        else if (togetherTime < TogetherSeconds)
            togetherTime = TogetherSeconds;
        else if (!togetherBox.Contains(x, y))
            togetherOpen = false;
        else if (togetherBack.Contains(x, y))
        {
            if (together!.Role == TogetherRole.Invited)
                together.Leave();
            togetherOpen = false;
        }
        else if (togetherPrev.Contains(x, y))
            SelectPeer(-1);
        else if (togetherNext.Contains(x, y))
            SelectPeer(1);
        else if (togetherAction.Contains(x, y))
            UseTogetherAction();
    }

    private void TogetherKey(Keys key)
    {
        switch (key)
        {
            case Keys.Left: SelectPeer(-1); break;
            case Keys.Right or Keys.Tab: SelectPeer(1); break;
            case Keys.Enter or Keys.Space when togetherTime < TogetherSeconds: togetherTime = TogetherSeconds; break;
            case Keys.Enter: UseTogetherAction(); break;
            case Keys.T or Keys.Escape or Keys.Back: togetherOpen = false; break;
        }
    }

    private void DrawTogether(SpriteBatch b)
    {
        TogetherRole role = together!.Role;
        bool pending = role == TogetherRole.Invited;
        bool idle = role == TogetherRole.Idle;
        if (gardenMode)
        {
            Rectangle face = DrawWoodKey(b, togetherButton, idle ? KeyFinish.Maple : pending ? KeyFinish.Brass : KeyFinish.Jade,
                togetherButton.Contains(hover));
            text.DrawSignLabel(b, T("together.title"), face, idle || pending ? Ink : Cream,
                Math.Clamp(face.Height * 4 / 9, 13, 18));
        }
        else
            DrawButton(b, togetherButton, T("together.title"), true, !idle);
        if (pending)
            FillRounded(b, new Rectangle(togetherButton.Right - 8, togetherButton.Y, 10, 10), ErrorInk, 5);
        if (!togetherOpen)
            return;

        LoadTogetherArt(b.GraphicsDevice);
        Fill(b, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height),
            new Color(12, 8, 32) * (.69f * TogetherProgress(0, .58f)));
        DrawTogetherStage(b);
        if (togetherTime > 1.06)
            DrawTogetherControls(b, role);
        if (togetherArt is not null)
        {
            DrawFinch(b, 0);
            DrawFinch(b, 1);
        }
    }

    private void DrawTogetherControls(SpriteBatch b, TogetherRole role)
    {
        bool idle = role == TogetherRole.Idle;
        TogetherPeer? peer = together!.Peer ?? togetherPeers.ElementAtOrDefault(togetherIndex);
        var (hint, action, enabled) = role switch
        {
            TogetherRole.Invited => (together.CanAccept ? "together.offer" : "together.login", "together.accept", together.CanAccept),
            TogetherRole.Inviting => ("together.waiting", "together.cancel", true),
            TogetherRole.Leading => ("together.host", "together.end", true),
            TogetherRole.Listening => ("together.guest", "together.leave", true),
            _ => (peer is null ? "together.requirements" : together.CanInvite ? "together.choose" : "together.pick",
                "together.invite", peer is not null && together.CanInvite)
        };
        string platform = T(ProviderLabel(idle ? config.Provider : together.Provider));
        string detail = translations.Get(hint, new { platform }).ToString();
        DrawTogetherTitle(b);
        DrawTogetherName(b, peer?.Name ?? T("together.empty"), idle && togetherPeers.Length > 1);
        int h = togetherBox.Height;
        float alpha = TogetherProgress(1.28f, TogetherSeconds);
        var row = new Rectangle(togetherBox.Left + togetherBox.Width / 12, togetherName.Bottom,
            togetherBox.Width * 5 / 6, (togetherAction.Top - togetherName.Bottom) / 2);
        Color captionInk = new Color(4, 26, 63) * alpha;
        text.DrawSignLabel(b, detail, row, captionInk, Math.Max(13, h / 21), maxEm: 32);
        row.Y += row.Height - 3;
        text.DrawSignLabel(b, T("together.local"), row, captionInk,
            Math.Max(12, h / 26), bold: false, maxEm: 32);
        DrawTogetherKey(b, togetherAction, enabled ? KeyFinish.Jade : KeyFinish.Oak, alpha, T(action), enabled);
        DrawTogetherKey(b, togetherBack, KeyFinish.Maple, alpha, T(role == TogetherRole.Invited ? "together.decline" : "playlists.back"));
    }
}
