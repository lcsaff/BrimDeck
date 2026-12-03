using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private readonly Dictionary<string, NoticeReplyEditor> _replies = new(StringComparer.Ordinal);
        private string? _replyChat;

        private void PruneReplies(IReadOnlyList<Notice> notices)
        {
            if (_replies.Count == 0) return;
            var live = notices.Select(WeChatRows.ChatOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
            foreach (string chat in _replies.Keys.Where(chat => !live.Contains(chat)).ToArray()) _replies.Remove(chat);
        }

        private FrameworkElement? ReplyStrip(Notice notice)
        {
            _replyChat = null;
            if (!_owner.CanReply(notice) || WeChatRows.ChatOf(notice) is not { } chat) return null;
            _replyChat = chat;
            var editor = ReplyEditor(chat);
            Detach(editor.Root);
            return editor.Root;
        }

        private NoticeReplyEditor ReplyEditor(string chat)
        {
            if (_replies.TryGetValue(chat, out var kept)) return kept;
            var editor = new NoticeReplyEditor(_ui, chat, Send, Finish, QueueRefresh, _desktop.Log);
            _replies[chat] = editor;
            return editor;

            Task<string?> Send(string text)
            {
                var current = Inbox.Notices.FirstOrDefault(item => WeChatRows.ChatOf(item) == chat && _owner.CanReply(item));
                return current is null
                    ? Task.FromResult<string?>(Loc.T("微信未运行或读不到窗口", "WeChat is not running, or its window cannot be read"))
                    : _owner.ReplyAsync(current, text);
            }

            void Finish()
            {
                Keyboard.ClearFocus();
                _desktop.EndTextInput(this);
            }
        }

        private NoticeReplyEditor? ActiveReply => _replyChat is { } chat && _replies.TryGetValue(chat, out var editor) ? editor : null;
        private bool ReplyKeepsPage() => ActiveReply is { } editor && (editor.Sending || editor.Root.IsKeyboardFocusWithin);
    }
}

internal sealed class NoticeReplyEditor
{
    internal Grid Root { get; }
    internal TextBox Box { get; }
    internal TextBlock Note { get; }
    internal bool Sending { get; private set; }

    private readonly Button _send;
    private readonly IPanelControls _ui;
    private readonly Func<string, Task<string?>> _sendReply;
    private readonly Action _finishTyping, _refresh;
    private readonly Action<Exception> _log;

    internal NoticeReplyEditor(IPanelControls ui, string chat, Func<string, Task<string?>> sendReply,
        Action finishTyping, Action refresh, Action<Exception> log)
    {
        _ui = ui;
        _sendReply = sendReply;
        _finishTyping = finishTyping;
        _refresh = refresh;
        _log = log;

        Box = NoticeTextField.Box(ui);
        Box.AcceptsReturn = false;
        Box.TextWrapping = TextWrapping.Wrap;
        Box.MinHeight = 32;
        Box.MaxHeight = 70;
        Box.MaxLength = 2000;
        Box.Padding = new Thickness(11, 6, 11, 6);
        Box.Background = ui.Brush(ui.Fill);
        AutomationProperties.SetName(Box, Loc.T("回复 ", "Reply to ") + chat);
        AutomationProperties.SetAutomationId(Box, "notices.reply.text");
        var hint = NoticeTextField.Hint(Box, Loc.T("回复", "Reply"), ui);
        var field = new Grid { Children = { Box, hint } };

        string sendName = Loc.T("发送", "Send");
        var icon = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily(UiFonts.IconChain),
            FontSize = 13,
            Foreground = ui.Brush(ui.Primary),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var face = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(ui.Corner(16)), Background = ui.Brush(ui.Fill), Child = icon };
        _send = ui.Bare(face, sendName, () => _ = SendAsync(),
            (over, down) => face.Background = ui.Brush(down ? ui.Hex("pressed") : over ? ui.FillSelected : ui.Fill));
        _send.ToolTip = sendName;
        _send.Width = 32;
        _send.Margin = new Thickness(8, 0, 0, 0);
        _send.VerticalAlignment = VerticalAlignment.Bottom;
        _send.IsEnabled = false;
        _send.Opacity = .4;
        AutomationProperties.SetAutomationId(_send, "notices.reply.send");

        Note = ui.Words("", 11.5, 18, ui.Tertiary);
        Note.TextTrimming = TextTrimming.CharacterEllipsis;
        Note.Margin = new Thickness(2, 0, 0, 4);
        Note.Visibility = Visibility.Collapsed;

        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(field);
        Grid.SetColumn(_send, 1);
        line.Children.Add(_send);
        Root = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.Children.Add(Note);
        Grid.SetRow(line, 1);
        Root.Children.Add(line);

        Box.TextChanged += (_, _) =>
        {
            RefreshButton();
            hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(Box.Text)) Note.Visibility = Visibility.Collapsed;
        };
        Box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = SendAsync();
        };
        Root.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!Root.IsKeyboardFocusWithin && !Sending) _refresh();
        };
    }

    internal async Task SendAsync()
    {
        string text = Box.Text.Trim();
        if (Sending || text.Length == 0) return;
        Sending = true;
        Box.IsReadOnly = true;
        Root.Opacity = .6;
        RefreshButton();
        string? error;
        try { error = await _sendReply(text); }
        catch (OperationCanceledException) { return; }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        { _log(failure); error = Loc.T("未能发送，请在微信中回复", "Could not send; reply in WeChat"); }
        finally
        {
            Sending = false;
            Box.IsReadOnly = false;
            Root.Opacity = 1;
            RefreshButton();
        }
        Note.Text = error ?? Loc.T("已发送", "Sent");
        Note.Foreground = _ui.Brush(error is null ? _ui.Tertiary : _ui.Hex("caution"));
        if (error is null)
        {
            bool typing = Root.IsKeyboardFocusWithin;
            Box.Clear();
            if (typing) _finishTyping();
        }
        Note.Visibility = Visibility.Visible;
        _refresh();
    }

    private void RefreshButton()
    {
        _send.IsEnabled = !Sending && !string.IsNullOrWhiteSpace(Box.Text);
        _send.Opacity = _send.IsEnabled ? 1 : .4;
    }
}
