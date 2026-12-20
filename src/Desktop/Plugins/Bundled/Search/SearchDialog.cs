using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Ui;
using K = Avalonia.Input.Key;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed class SearchDialog : Window
{
    readonly TextBox query = Field("City, state, address or landmark");
    readonly TextBlock status = Note("");
    readonly StackPanel rows = Col(4);
    readonly ScrollViewer scroll = new();
    readonly Func<string, CancellationToken, Task<Place[]>> lookup;
    bool waiting;
    readonly CancellationToken lifetime;
    CancellationTokenSource? pending;
    IReadOnlyList<Place> results = [];
    int selected = -1;

    public SearchDialog(
        Func<string, CancellationToken, Task<Place[]>> lookup,
        IReadOnlyList<Place> recent,
        CancellationToken lifetime
    )
    {
        this.lookup = lookup;
        this.lifetime = lifetime;
        Title = "Search OpenStreetMap";
        Width = 570;
        Height = 480;
        MinWidth = 400;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.Panel;
        query.MaxLength = 300;
        var submit = Btn("Search", Submit, accent: true);
        submit.Margin = new(8, 0, 0, 0);
        scroll.Content = rows;
        var footer = Note(
            "As you type, Photon receives your search and approximate map view.   © OpenStreetMap contributors"
        );
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new(18) };
        layout.Children.Add(Col(12, Columns("*,Auto", query, submit), status, Rule()));
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;

        void Reset()
        {
            pending?.Cancel();
            var text = query.Text?.Trim() ?? "";
            var matches = recent
                .Where(p =>
                    p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || p.Context.Contains(text, StringComparison.OrdinalIgnoreCase)
                )
                .ToArray();
            if (text.Length >= 2)
                Search(text, debounce: true);
            else if (matches.Length > 0)
                ShowPlaces(matches, "Recent places   ·   ↓ to choose   ·   Enter to go", false);
            else if (text.Length > 0)
                ShowPlaces([], "Type another character to search automatically.", false);
            else
            {
                ShowPlaces([], "Type to search worldwide or try an example", false);
                foreach (
                    var example in new[]
                    {
                        "Kansas",
                        "Kansas City, Missouri",
                        "Golden Gate Bridge",
                        "221B Baker Street, London",
                    }
                )
                {
                    var button = Btn(
                        example,
                        () =>
                        {
                            query.Text = example;
                            query.Focus();
                            query.SelectAll();
                        },
                        "go",
                        flat: true
                    );
                    rows.Children.Add(button);
                }
            }
        }

        Reset();
        query.TextChanging += (_, _) => Reset();
        Opened += (_, _) => query.Focus();
        Closed += (_, _) => pending?.Cancel();
        AddHandler(KeyDownEvent, HandleKey, RoutingStrategies.Tunnel);
    }

    void Submit()
    {
        var text = query.Text?.Trim();
        query.Focus();
        if (string.IsNullOrEmpty(text) || (!waiting && pending is { IsCancellationRequested: false }))
            return;
        pending?.Cancel();
        Search(text, debounce: false);
    }

    async void Search(string text, bool debounce)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        pending = request;
        waiting = debounce;
        ShowPlaces([], "Searching OpenStreetMap…", false);
        try
        {
            if (debounce)
                await Task.Delay(450, request.Token);
            request.Token.ThrowIfCancellationRequested();
            waiting = false;
            var places = await lookup(text, request.Token);
            if (!request.IsCancellationRequested)
                ShowPlaces(
                    places,
                    places.Length == 0
                        ? "No matches. Check the spelling or add a city, region or country."
                        : "↑ ↓ to choose   ·   Enter to go   ·   Esc to close",
                    true
                );
        }
        catch (Exception ex)
            when (ex
                    is OperationCanceledException
                        or HttpRequestException
                        or JsonException
                        or UriFormatException
            )
        {
            if (!request.IsCancellationRequested)
                status.Text = ex switch
                {
                    UriFormatException => "Set ATLASFORGE_PHOTON to an HTTPS Photon API URL.",
                    HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } =>
                        "The search service is busy. Please wait before trying again.",
                    _ => "Couldn’t load places. Check your connection and press Enter to retry.",
                };
        }
        finally
        {
            if (pending == request)
                pending = null;
        }
    }

    void ShowPlaces(IReadOnlyList<Place> places, string message, bool selectFirst)
    {
        status.Text = message;
        results = places;
        rows.Children.Clear();
        scroll.ScrollToHome();
        selected = -1;
        foreach (var place in places)
        {
            var row = Btn("", () => Choose(place), flat: true);
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Content = Columns(
                "*,Auto",
                Col(2, T(place.Name, bold: true), T(place.Context, UiMetrics.SmallFont, Palette.Muted)),
                T(place.Kind, UiMetrics.SmallFont, Palette.Mint, true)
            );
            ToolTip.SetTip(row, string.Join(", ", place.Name, place.Context));
            rows.Children.Add(row);
        }
        if (selectFirst && places.Count > 0)
            SelectRow(0);
    }

    void Choose(Place place)
    {
        if (Owner is Editor editor && (editor.PendingOperation != null || !editor.ApplyPendingEdits()))
        {
            status.Text = "Finish or cancel your current edit before moving the map.";
            return;
        }
        Close(place);
    }

    void SelectRow(int index)
    {
        if (selected >= 0)
            ((Button)rows.Children[selected]).Background = Avalonia.Media.Brushes.Transparent;
        selected = index;
        var row = (Button)rows.Children[index];
        row.Background = Palette.ActiveTool;
        row.BringIntoView();
    }

    void HandleKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == K.Escape)
            Close();
        else if (e.Key is K.Up or K.Down && results.Count > 0)
        {
            query.Focus();
            SelectRow(Math.Clamp(selected + (e.Key == K.Down ? 1 : -1), 0, rows.Children.Count - 1));
        }
        else if (e.Key == K.Enter && query.IsFocused)
        {
            if (selected < 0)
                Submit();
            else
                Choose(results[selected]);
        }
        else
            return;
        e.Handled = true;
    }
}
