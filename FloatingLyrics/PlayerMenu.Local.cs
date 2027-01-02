using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private bool localFromPlayer;
    private Rectangle LocalContinue => ScanRect(429, 267, 142, 30);
    private bool CanContinueLocal => accountError is null && LocalLibrary.HasPlaylists && localImport is null;
    private int localFocus;
    private CancellationTokenSource? localCancellation;
    private Task<(bool Imported, string? Error)>? localImport;

    private void HandleLocalKey(Keys key)
    {
        if (key is Keys.Escape or Keys.L)
            BackFromLocal();
        else if (key == Keys.Tab)
            localFocus = localFocus % (CanContinueLocal ? 3 : 2) + 1;
        else if (localFocus == 3 && CanContinueLocal)
            FinishLocalImport();
        else
            PickLocalFiles(folder: localFocus != 2);
    }

    private void BackFromLocal()
    {
        if (localFromPlayer)
        {
            CloseAccountPanel();
            ReleaseProviderScene();
            Layout();
        }
        else
            OpenProviderPicker();
    }

    private void PickLocalFiles(bool folder)
    {
        if (localImport is not null)
            return;
        accountError = null;
        localCancellation = new CancellationTokenSource();
        localImport = ImportAsync(LocalLibrary, localCancellation.Token);

        async Task<(bool, string?)> ImportAsync(LocalMusicCatalog library, CancellationToken token)
        {
            try
            {
                string[] files = await LocalMusicFiles.PickAsync(folder, T(folder ? "local.folder" : "local.files"),
                    T("local.filter"), token).ConfigureAwait(false);
                if (files.Length == 0)
                    return (false, null);
                await library.ImportAsync(files, folder, token).ConfigureAwait(false);
                return (true, null);
            }
            catch (OperationCanceledException) { return (false, null); }
            catch (MusicServiceException error) { return (false, error.MessageKey); }
            catch (Exception error)
            {
                warn($"Could not import local music ({error.GetType().Name}).");
                return (false, "local.read-error");
            }
        }
    }

    private void CancelLocalImport()
    {
        localCancellation?.Cancel();
        localCancellation?.Dispose();
        localCancellation = null;
        localImport = null;
    }

    private void UpdateLocalImport()
    {
        if (!ShowingScan || localImport is not { IsCompletedSuccessfully: true } task)
            return;
        CancelLocalImport();
        accountError = task.Result.Error;
        if (task.Result.Imported)
            FinishLocalImport();
    }

    private void FinishLocalImport()
    {
        bool animate = maple is not null && !artUnavailable;
        // Adding another playlist must not interrupt a local song already playing.
        ResetLibrary();
        EnterPlayer(animate);
    }

    private void DrawLocalImport(SpriteBatch b)
    {
        if (localImport is not null)
        {
            DrawScanNotice(b, T("local.loading"));
            return;
        }
        if (accountError is not null)
        {
            DrawScanNotice(b, T(accountError));
            return;
        }

        bool existing = LocalLibrary.HasPlaylists;
        bool over = existing && (LocalContinue.Contains(hover) || localFocus == 3);
        Fill(b, accountQr, new Color(255, 242, 209));
        int iconY = existing ? 142 : 151;
        DrawSignEmblem(b, ScanRect(499, iconY - 1, 2, 2).Center, ScanRect(0, 0, 49, 49).Width, "local", 1);
        Line(T("local.formats"), iconY + 27, 15, ScanInk);
        Line("MP3 · FLAC · WAV · M4A", iconY + 52, 12, ScanInk);
        Line("AAC · WMA · M3U · M3U8", iconY + 70, 12, ScanInk);
        Line(T("local.lyrics"), iconY + 94, 12, GardenTheme.Strong);
        if (existing)
        {
            var area = LocalContinue;
            if (over)
                area.Y -= 2;
            FillRounded(b, area, over ? GardenTheme.Strong : GardenTheme.Accent, 5);
            text.DrawSignLabel(b, T("local.continue"), area, Cream, Math.Max(11, area.Height / 2));
        }

        void Line(string value, int y, int size, Color color) =>
            text.DrawSignLabel(b, value, ScanRect(408, y, 184, 22), color, Math.Max(10, (int)MathF.Round(size * scanScene.Height / 450f)));
    }
}
