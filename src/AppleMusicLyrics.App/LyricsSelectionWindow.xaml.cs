using System.IO;
using System.Windows;
using System.Windows.Controls;
using AppleMusicLyrics.App.Localization;
using AppleMusicLyrics.App.Presentation;
using AppleMusicLyrics.Application.Services;
using AppleMusicLyrics.Core.Matching;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Core.Parsing;
using AppleMusicLyrics.Core.Sync;
using AppleMusicLyrics.Infrastructure.Windows.Import;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace AppleMusicLyrics.App;

public partial class LyricsSelectionWindow : Window
{
    private readonly LyricsRuntimeService _runtime;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly LyricsSynchronizer _previewSynchronizer = new();
    private readonly LocalizationManager _text = LocalizationManager.Instance;
    private IReadOnlyList<LyricsChoice> _sourceChoices = [];
    private LyricsChoice? _imported;
    private string? _importedName;
    private bool _importing;
    private bool _updatingChoices;
    private int _failedSources;
    private LyricsDocument? _previewDocument;
    private int? _previewLine;
    private bool _trackChanged;
    private bool _closed;

    public int TrackGeneration { get; }

    public LyricsSelectionWindow(LyricsRuntimeService runtime, RuntimeSnapshot target)
    {
        _runtime = runtime;
        TrackGeneration = target.TrackGeneration;
        InitializeComponent();
        TrackTitleText.Text = OverlaySnapshotPresenter.CreatePlayer(target).WindowTitle;
        if (target.Document is { Lines.Count: > 0 } current)
            SetChoices([new(current, target.Resolution.Source)], target);
        Loaded += SearchOnLoad;
    }

    private async void SearchOnLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= SearchOnLoad;
        await SearchAsync(refresh: false);
    }

    public void ObserveTrack(RuntimeSnapshot snapshot)
    {
        if (_trackChanged || _closed) return;
        if (snapshot.Player is null || snapshot.TrackGeneration != TrackGeneration)
        {
            _trackChanged = true;
            _lifetime.Cancel();
            SearchStatusText.Text = _text.Text("Lyrics.Selection.TrackChanged");
            ChoicesList.IsEnabled = RetryButton.IsEnabled = AutomaticButton.IsEnabled = UseButton.IsEnabled = false;
            ImportButton.IsEnabled = false;
            ImportStatusText.Visibility = Visibility.Collapsed;
            RememberChoiceCheckBox.IsEnabled = false;
        }
        else
        {
            AutomaticButton.IsEnabled = snapshot.CanManageLyrics && (snapshot.IsManualSelection || snapshot.HasRememberedLyrics);
            ImportButton.IsEnabled = snapshot.CanManageLyrics && !_importing;
            UseButton.IsEnabled = ImportButton.IsEnabled && ChoicesList.SelectedItem is ChoiceRow;
            UpdatePreview(snapshot);
        }
    }

    private async Task SearchAsync(bool refresh)
    {
        var target = _runtime.GetFrameSnapshot();
        ObserveTrack(target);
        if (_trackChanged || _closed || !target.CanManageLyrics) return;
        RetryButton.IsEnabled = false;
        SearchStatusText.Text = _text.Text("Lyrics.Selection.Searching");
        var token = _lifetime.Token;
        try
        {
            var result = await Task.Run(() => _runtime.SearchLyricsChoicesAsync(target, refresh, token), token);
            if (_closed || _trackChanged) return;
            _failedSources = result.FailedSources;
            SetChoices(result.Choices, target);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!_closed && !_trackChanged) SearchStatusText.Text = _text.Text("Lyrics.Selection.SearchFailed");
        }
        finally
        {
            if (!_closed && !_trackChanged) RetryButton.IsEnabled = true;
        }
    }

    private async void ImportButton_OnClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = _text.Text("Lyrics.Selection.Import"),
            Filter = _text.Text("Lyrics.Selection.LocalFile") + " (*.lrc, *.ttml)|*.lrc;*.ttml",
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) == true) await ImportFileAsync(picker.FileName);
    }

    internal async Task ImportFileAsync(string path)
    {
        var target = _runtime.GetFrameSnapshot();
        ObserveTrack(target);
        if (_closed || _trackChanged || _importing || !target.CanManageLyrics || target.Player is not { } player) return;

        _importing = true;
        ImportButton.IsEnabled = UseButton.IsEnabled = false;
        ImportStatusText.Text = _text.Text("Lyrics.Selection.Importing");
        ImportStatusText.Visibility = Visibility.Visible;
        var token = _lifetime.Token;
        try
        {
            var choice = await Task.Run(() => LocalLyricsImporter.Read(path, player, token), token);
            if (_closed || _trackChanged) return;
            var snapshot = _runtime.GetFrameSnapshot();
            ObserveTrack(snapshot);
            if (_trackChanged) return;
            _imported = choice;
            _importedName = Path.GetFileName(path);
            SetChoices(_sourceChoices, snapshot, choice.Document.SourceFile);
            ImportStatusText.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (InvalidDataException) { ImportStatusText.Text = _text.Text("Lyrics.Selection.ImportTooLarge"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            ImportStatusText.Text = _text.Text("Lyrics.Selection.ImportReadFailed");
        }
        catch (Exception error) when (error is FormatException or System.Xml.XmlException or ArgumentException
            or OverflowException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            ImportStatusText.Text = _text.Text("Lyrics.Selection.ImportInvalid");
        }
        finally
        {
            _importing = false;
            if (!_closed && !_trackChanged) ObserveTrack(_runtime.GetFrameSnapshot());
        }
    }

    private void SetChoices(IReadOnlyList<LyricsChoice> choices, RuntimeSnapshot target, string? preferredSource = null)
    {
        // An in-flight search may finish after the file picker. Preserve the local preview.
        _sourceChoices = choices;
        var previous = preferredSource ?? (ChoicesList.SelectedItem as ChoiceRow)?.Choice.Document.SourceFile;
        var candidates = _imported is null ? choices : choices.Prepend(_imported)
            .DistinctBy(choice => choice.Document.SourceFile, StringComparer.OrdinalIgnoreCase);
        var rows = candidates.Select(choice =>
        {
            var document = choice.Document;
            var source = string.IsNullOrWhiteSpace(choice.ProviderName)
                ? OverlaySnapshotPresenter.GetSourceLabel(document, choice.Source, _text) : choice.ProviderName;
            if (ReferenceEquals(choice, _imported)) source += " · " + _importedName;
            if (choice.Source == LyricsResolutionSource.AppleMusicCache && !ReferenceEquals(document, target.Document))
                source = _text.Format("Lyrics.Selection.Unverified", source);
            if (ReferenceEquals(document, target.Document) || (choice.Source == LyricsResolutionSource.LocalFile
                && document.SourceFile == target.Document?.SourceFile))
                source = _text.Format("Lyrics.Selection.Current", source);
            var duration = document.DurationSeconds is > 0 ? TimeParser.FormatTimestamp(document.DurationSeconds.Value) : "—";
            var stats = _text.Format("Debug.Counts", document.Lines.Count, document.Lines.Count(LyricWordTiming.IsUsable),
                document.Lines.Count(line => LyricsTranslationFilter.IsMeaningful(line.Translation)));
            var id = CatalogLyricsId.ForDocument(document);
            var details = string.Join(" · ", new[] { id, duration, stats }.Where(value => !string.IsNullOrWhiteSpace(value)));
            return new ChoiceRow(choice, source, details);
        }).ToArray();
        // Ignore the temporary empty selection when replacing the rows. If the selected
        // document survives a background search, preserve any text selection or scroll.
        _updatingChoices = true;
        try
        {
            ChoicesList.ItemsSource = rows;
            ChoicesList.SelectedItem = rows.FirstOrDefault(row => row.Choice.Document.SourceFile == previous) ?? rows.FirstOrDefault();
        }
        finally { _updatingChoices = false; }
        ObserveTrack(_runtime.GetFrameSnapshot());
        if (_trackChanged) return;
        SearchStatusText.Text = _failedSources > 0
            ? _text.Format("Lyrics.Selection.PartialResults", rows.Length, _failedSources)
            : rows.Length == 0 ? _text.Text("Lyrics.Selection.NoResults")
            : _text.Format("Lyrics.Selection.Results", rows.Length);
    }

    private void ChoicesList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingChoices) ObserveTrack(_runtime.GetFrameSnapshot());
    }

    private void UpdatePreview(RuntimeSnapshot snapshot)
    {
        if (ChoicesList.SelectedItem is not ChoiceRow row || snapshot.Player is not { } player)
        {
            if (_previewDocument is null) return;
            _previewDocument = null;
            PreviewTextBox.Clear();
            PreviewTitleText.Text = _text.Text("Lyrics.Selection.Preview");
            return;
        }

        var document = row.Choice.Document;
        var position = _previewSynchronizer.Resolve(document, player, _runtime.LyricsOffsetSeconds, _runtime.ApplyNativeLyricOffset);
        if (ReferenceEquals(_previewDocument, document) && (_previewLine == position.CurrentIndex
            || PreviewTextBox.SelectionLength > 0 || PreviewTextBox.VerticalOffset > 0)) return;
        _previewDocument = document;
        _previewLine = position.CurrentIndex;
        PreviewTitleText.Text = _text.Format("Lyrics.Selection.PreviewAt", TimeParser.FormatTimestamp(player.Position));
        var index = Math.Max(0, (position.CurrentIndex ?? 0) - 1);
        PreviewTextBox.Text = string.Join(Environment.NewLine + Environment.NewLine, document.Lines.Skip(index).Take(4)
            .Select(line => (ReferenceEquals(line, position.CurrentLine) ? "▶ " : "") + TimeParser.FormatTimestamp(line.Begin) + "  " + line.Text
                + (line.Translation is { Length: > 0 } translation ? Environment.NewLine + translation : string.Empty)));
        PreviewTextBox.ScrollToHome();
    }

    private async void RetryButton_OnClick(object sender, RoutedEventArgs e) => await SearchAsync(refresh: true);

    private void UseButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (ChoicesList.SelectedItem is ChoiceRow row) SelectLyrics(row.Choice);
    }

    private void AutomaticButton_OnClick(object sender, RoutedEventArgs e) => SelectLyrics(null);

    private void SelectLyrics(LyricsChoice? choice)
    {
        if (_trackChanged || _closed) return;
        try
        {
            if (_runtime.RequestLyricsSelection(TrackGeneration, choice, RememberChoiceCheckBox.IsChecked == true)) Close();
            else ObserveTrack(_runtime.GetFrameSnapshot());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SearchStatusText.Text = _text.Text("Lyrics.Selection.SaveFailed");
        }
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.OnClosed(e);
    }

    private sealed record ChoiceRow(LyricsChoice Choice, string Name, string Details);
}
