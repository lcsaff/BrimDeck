using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private IDesktopNoticePageAddon? _addon;
        private IDesktopNoticePageAddons? _addonSource;
        private int _addonRevision;
        private double _height = 280;

        private bool BindAddon()
        {
            if (!_pageOpen || !IsLoaded) return false;
            var providers = _desktop.Providers<IDesktopNoticePageAddons>();
            if (_addonSource is { } current && providers.Any(provider => ReferenceEquals(provider, current))) return false;
            bool changed = _addon is not null;
            ReleaseAddon();
            foreach (var provider in providers)
            {
                try
                {
                    _addon = provider.CreateNoticePageAddon(new(_request, _ui, FindMoments, AddonChanged, FocusEditor, FinishEditing)
                    {
                        HasCode = notice => VerificationCode.Find(notice.Title, notice.Body) is not null,
                        Dismiss = Inbox.DismissAgenda
                    });
                    if (_addon is not null)
                    {
                        _addonSource = provider;
                        changed = true;
                        break;
                    }
                }
                catch (Exception ex) { _desktop.Log(ex); }
            }
            if (changed) _addonRevision++;
            return changed;
        }

        private void ReleaseAddon()
        {
            var prior = _addon;
            _addon = null;
            _addonSource = null;
            prior?.Closed();
        }

        private static IReadOnlyList<DesktopNoticeMoment> FindMoments(Notice notice)
        {
            DateTime today = DateTime.Today;
            return [.. NoticeAgenda.Read(notice, TimeZoneInfo.Local).Times.Select(time =>
            {
                var moment = time.Moment;
                return new DesktopNoticeMoment(moment.Start, moment.End, moment.AllDay, moment.InTitle,
                    moment.Index, moment.Length, moment.Text, NoticeMoments.Label(moment, today), NoticeMoments.Brief(moment, today), time.Detail)
                {
                    FromReminder = time.FromReminder
                };
            })];
        }

        private void AddonChanged()
        {
            _addonRevision++;
            _focusKey = null;
            if (IsLoaded) Refresh();
        }

        private void FocusEditor(TextBox box) => _desktop.BeginTextInput(box);
        private void FinishEditing() => _desktop.EndTextInput(this);
    }
}
