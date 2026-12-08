using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ostrovok.Views;

/// <summary>Local text cleanup plus opt-in AI prompts routed through the selected chat provider.</summary>
public sealed class TextTab : TabPage
{
    readonly TextBox _input = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        MinHeight = 86,
        FontSize = 13,
        Padding = new Thickness(12),
        BorderThickness = new Thickness(1)
    };

    public TextTab()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        heading.Children.Add(UI.Text("Текст", 17, true));
        var privacy = UI.Text("Локальная обработка", 10.5, false, true);
        privacy.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(privacy, Dock.Right);
        heading.Children.Add(privacy);
        SetRow(heading, 0); Children.Add(heading);

        var local = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        local.Children.Add(UI.Btn("Очистить", () => Transform(s => System.Text.RegularExpressions.Regex.Replace(s.Trim(), @"\s+", " "))));
        local.Children.Add(UI.Btn("Раскладка", () => Transform(TextTools.FixLayout)));
        local.Children.Add(UI.Btn("Транслит", () => Transform(TextTools.Translit)));
        local.Children.Add(UI.Btn("ABC", () => Transform(s => s.ToUpperInvariant())));
        local.Children.Add(UI.Btn("abc", () => Transform(s => s.ToLowerInvariant())));
        local.Children.Add(UI.Btn("Копировать", Copy));
        SetRow(local, 1); Children.Add(local);

        _input.SetResourceReference(Control.ForegroundProperty, "Fg");
        _input.SetResourceReference(Control.BackgroundProperty, "Card");
        _input.SetResourceReference(Control.BorderBrushProperty, "TileStroke");
        _input.TextChanged += (_, _) => { };
        _input.ToolTip = "Вставьте или напишите текст. Локальные действия ничего не отправляют в интернет.";
        SetRow(_input, 2); Children.Add(_input);

        var ai = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        ai.Children.Add(UI.Text("ИИ · промпт попадёт в буфер, отправка только после вашего подтверждения", 10.5, false, true));
        var actions = new WrapPanel();
        actions.Children.Add(UI.Btn("Перевести", () => AskAi("Переведи текст ниже на русский. Сохрани смысл и форматирование.")));
        actions.Children.Add(UI.Btn("Исправить", () => AskAi("Исправь орфографию и пунктуацию. Не меняй смысл и тон.")));
        actions.Children.Add(UI.Btn("Сократить", () => AskAi("Кратко сократи текст, сохранив ключевые факты.")));
        actions.Children.Add(UI.Btn("Объяснить", () => AskAi("Объясни этот текст простыми словами и перечисли главные мысли.")));
        actions.Children.Add(UI.Btn("Ответить", () => AskAi("Составь короткий, вежливый ответ на сообщение ниже.")));
        ai.Children.Add(actions);
        SetRow(ai, 3); Children.Add(ai);

        var hint = UI.Text("ИИ-действие откроет выбранный чат. Вставьте скопированный запрос и решите, отправлять ли его.", 10, false, true);
        hint.Margin = new Thickness(0, 3, 0, 0);
        SetRow(hint, 4); Children.Add(hint);
    }

    void Transform(Func<string, string> action)
    {
        if (string.IsNullOrWhiteSpace(_input.Text)) return;
        _input.Text = action(_input.Text);
        _input.CaretIndex = _input.Text.Length;
        _input.Focus();
    }

    void Copy()
    {
        if (string.IsNullOrEmpty(_input.Text)) return;
        try { Clipboard.SetText(_input.Text); }
        catch { Hub.Notices.Push("Текст", "Буфер занят", "Попробуйте ещё раз."); }
    }

    void AskAi(string instruction)
    {
        var text = _input.Text.Trim();
        if (text.Length == 0) return;
        try
        {
            Clipboard.SetText(instruction + Environment.NewLine + Environment.NewLine + text);
            ChatWindow.ShowChat(Hub.S.ChatProvider);
            App.Island?.CloseIsland();
            Hub.Notices.Push("Текст", "Запрос подготовлен", "Вставьте его в чат и отправьте, если всё верно.");
        }
        catch (Exception ex) { AppSettings.Log("text ai prompt: " + ex.Message); }
    }
}