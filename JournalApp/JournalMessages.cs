using JournalApp.SettingsForms;
using JournalApp.UserControls;
using JournalDB;
using Microsoft.VisualBasic.ApplicationServices;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Configuration;
using System.Data;
using System.Data.Entity;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
//using static System.Runtime.InteropServices.JavaScript.JSType;

namespace JournalApp
{
    public partial class JournalMessages : JournalAppDataForm, IPreparation
    {
        Parameters parameters;
        bool AllowRead = false;
        bool AllowWrite = false;
        bool AllowPin = false;
        protected List<JournalTypeUserTypeRight>? JournalTypeUserTypeRights;
        ThemePalette CurrentPalette = new ThemePalette();
        Shift SelectedStartShift;
        Shift SelectedEndShiftIncluded;

        int AllowToEditRecordAfterShift = 30;
        int IsAddingDate = 0;
        FilterParameters CurrentFilter = new FilterParameters();
        FilterParameters PinnedFilter = new FilterParameters();
        int? newMsgID;
        int? SavedSplitterDistance;

        private static readonly Font DateLabelFont = new Font(SystemFonts.DefaultFont.FontFamily, 14);
        private static readonly Padding MessagePadding = new Padding(20, 5, 5, 5);
        private static readonly Padding DateLabelMargin = new Padding(10, 10, 10, 10);

        public JournalMessages()
        {
            InitializeComponent();
            InitDates();
            SetDefaultSplitterPosition();
            Load += JournalMessages_Load;
            tlpMessagesCurrent.CellBorderStyle = TableLayoutPanelCellBorderStyle.Single;
            cbFilterFavorite.SelectedIndex = 0;
        }

        private void InitDates()
        {
            var to_dt = DateTime.Today.AddDays(1);
            SelectedEndShiftIncluded = new Shift(to_dt, false);
            var from_dt = to_dt.AddDays(-7);// to_dt.AddDays(-(int)to_dt.DayOfWeek - 7);// new DateTime(to_dt.Year, to_dt.Month, 1).AddMonths(-1);
            SelectedStartShift = new Shift(from_dt, false);
            dtpSelectedStartDate.Value = from_dt;
            dtpSelectedEndDateInclude.Value = to_dt;

        }

        private void JournalMessages_Load(object? sender, EventArgs e)
        {

            // Refresh();
        }
        private void Log(string stage, Stopwatch sw)
        {
            var path = Path.Combine(Path.GetTempPath(), $"journal_perf_{parameters?.JournalTypeID}_{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {stage}: {sw.ElapsedMilliseconds} ms{Environment.NewLine}");
            sw.Restart();
        }

        public void Prepare()
        {
            using (var Database = new DB())
            {
                if (Tag is Parameters parameters)
                {
                    this.parameters = parameters;
                    var res = 0;
                    JournalTypeUserTypeRights = (from u in Database.Users
                                                 from ut in u.UserTypes
                                                 join jtutr in Database.JournalTypeUserTypeRights on ut.UserTypeID equals jtutr.UserTypeID
                                                 where u.UserID == parameters.UserID && jtutr.JournalTypeID == parameters.JournalTypeID
                                                 select jtutr).ToList();
                    JournalTypeUserTypeRights?.FindAll(j => j.JournalTypeID == parameters.JournalTypeID).ForEach(jt => res |= jt.bUserTypeRight);
                    AllowRead = (res & 1) == 1;
                    AllowWrite = (res & 2) == 2;
                    AllowPin = (res & 4) == 4;

                    var jt = Database.JournalTypes.Where(jt => jt.JournalTypeID == parameters.JournalTypeID).FirstOrDefault();
                    if (jt != null)
                    {
                        this.Text = jt.JournalTypeName;
                    }


                    cbFilterShift.DataSource = new[] { new { Shift = "-", N = 0 }, new { Shift = "Смена 1", N = 1 }, new { Shift = "Смена 2", N = 2 }, new { Shift = "Смена 3", N = 3 }, new { Shift = "Смена 4", N = 4 } };
                    cbFilterShift.DisplayMember = "Shift";
                    cbFilterShift.ValueMember = "N";

                    //TODO:Заменить номер журнала на проверку JournalType.ProductionShiftActive
                    if (parameters.ProductionShiftActive)
                    {
                        lblFilterShift.Visible = true;
                        cbFilterShift.Visible = true;
                    }
                    else
                    {
                        lblFilterShift.Visible = false;
                        cbFilterShift.Visible = false;
                    }
                    Refresh();
                }
                btnCreateMessage.Enabled = AllowWrite;
            }
        }

        public override void Refresh()
        {
            var sw = Stopwatch.StartNew();
            base.Refresh(); Log("base.Refresh", sw);
            try
            {
                Cursor = Cursors.WaitCursor;
                Application.DoEvents();
                var focusedMessage = GetFocused();
                // Сохраняем текущую позицию прокрутки
                int scrollPosition = tlpMessagesCurrent.VerticalScroll.Value;

                this.AutoScaleMode = AutoScaleMode.None;
                this.AutoScaleMode = AutoScaleMode.Font;
                this.PerformAutoScale(); Log("autoscale", sw);

                this.BackColor = CurrentPalette.BackgroundForm;
                splitContainer1.BackColor = CurrentPalette.BackgroundSplitContainer;
                pnlSearchCurrent.BackColor = CurrentPalette.BackgroundSearchPanel;
                tlpMessagesCurrent.BackColor = CurrentPalette.BackgroundList;
                tlpMessagesPermanent.BackColor = CurrentPalette.BackgroundList;

                var now = DateTime.Now;
                using (var Database = new DB())
                {
                    var start = SelectedStartShift.ShiftStartsAt();
                    var end = SelectedEndShiftIncluded.ShiftEndsAt();
                    var msglist = Database.Messages.Where(msg => msg.JournalTypeID == parameters.JournalTypeID && start <= msg.CreatingDate && end >= msg.CreatingDate).ToList();
                    var msgcurrent = msglist.FindAll(m =>
                        (
                            CurrentFilter.UserID > 0
                            ?
                                m.UserID == CurrentFilter.UserID
                            :
                                true
                        )
                        &&
                        (
                            CurrentFilter.ShiftNumber > 0
                            ?
                                m.Shift.GetShiftNumber() == CurrentFilter.ShiftNumber
                            : true
                        )

                    );

                    IQueryable<JournalDB.Favorite> favlist = null;

                    if (!string.IsNullOrEmpty(CurrentFilter.ContainsText) || CurrentFilter.IsFavorite.HasValue)
                    {
                        favlist = from f in Database.Favorites
                                  join msg in Database.Messages on f.MessageID equals msg.MessageID
                                  where msg.JournalTypeID == parameters.JournalTypeID && f.UserID == parameters.UserID
                                  select f;
                    }

                    if (!string.IsNullOrEmpty(CurrentFilter.ContainsText) && favlist != null)
                    {
                        var msgWithText = msgcurrent.FindAll(m =>
                        (
                            !string.IsNullOrEmpty(CurrentFilter.ContainsText)
                            ?
                                m.MessageText?.Contains(CurrentFilter.ContainsText) ?? false
                            : true
                        )
                        );
                        favlist = favlist.Where(m => m.Note.Contains(CurrentFilter.ContainsText));
                        var favIDs = favlist.Select(f => f.MessageID).ToList();
                        var msgFavWithText = msgcurrent.Where(m => favIDs.Contains(m.MessageID)).ToList();
                        msgcurrent = msgWithText.Union(msgFavWithText).Distinct().ToList();
                    }

                    if (CurrentFilter.IsFavorite.HasValue && favlist != null)
                    {
                        if (CurrentFilter.IsFavorite.Value)
                        {
                            var favIDs = favlist.Select(f => f.MessageID).ToList();
                            msgcurrent = msgcurrent.Where(m => favIDs.Contains(m.MessageID)).ToList();
                        }
                        else
                        {
                            var favIDs = favlist.Select(f => f.MessageID).ToList();
                            msgcurrent = msgcurrent.Where(m => !favIDs.Contains(m.MessageID)).ToList();
                        }
                    }


                    var pinnedSelectedShiftFrom = new Shift(dtpPermanentFrom.Value.Date, false);
                    var pinnedSelectedShiftTo = new Shift(dtpPermanentTo.Value.Date, false).NextShift().NextShift();
                    List<JournalDB.Message> msgpinned;
                    if (!cbFullPinned.Checked)
                    {
                        msgpinned = msglist;
                    }
                    else
                    {
                        var ShiftTo = new Shift(dtpPermanentTo.Value.Date, false);
                        var ShiftFrom = new Shift(dtpPermanentFrom.Value.Date, false);

                        msgpinned = msglist.FindAll(m =>
                            ShiftFrom.ShiftStartsAt() < m.CreatingDate
                            &&
                            ShiftTo.ShiftEndsAt() > m.CreatingDate
                            &&
                            (
                                PinnedFilter.UserID > 0
                                ?
                                    m.UserID == PinnedFilter.UserID
                                :
                                    true
                            )

                            &&
                            (
                                !string.IsNullOrEmpty(PinnedFilter.ContainsText)
                                ?
                                    m.MessageText.Contains(PinnedFilter.ContainsText)
                                : true
                            )
                        );
                    }
                    Log("sql + filters. FillList Start", sw);

                    FillList(ref tlpMessagesCurrent, msgcurrent, false);
                    Log("FillList current", sw);
                    var pinnedMessages = msgpinned.Where(m => m.IsPinned);
                    bool showallMessages = cbFullPinned.Checked;
                    var visibleMessages = showallMessages ? pinnedMessages : pinnedMessages.Where(m => m.StartPin <= now && m.StopPin >= now);
                    FillList(ref tlpMessagesPermanent, visibleMessages.ToList(), true);
                    Log("FillList pinned", sw);


                    Application.DoEvents();
                    ResizeLayoutControls();
                    Log("DoEvents + Resize", sw);




                    //var userIDs = Database.Messages.Select(m => m.UserID).Distinct().ToList();
                    //var users = Database.Users.Where(u => userIDs.Contains(u.UserID)).ToList();
                    {
                        var users = (from m in Database.Messages
                                     join u in Database.Users on m.UserID equals u.UserID
                                     where m.JournalTypeID == parameters.JournalTypeID
                                     select u).Distinct().ToList();
                        users.Insert(0, new JournalDB.User() { UserID = 0, UserName = "-" });
                        int savedUserID = 0;
                        try
                        {
                            if (cbFilterUser.SelectedValue != null)
                                savedUserID = (int)cbFilterUser.SelectedValue;
                        }
                        catch { }

                        int UserPositionIndex = 0;
                        if (savedUserID != 0)
                        {
                            UserPositionIndex = users.FindIndex(u => u.UserID == savedUserID);
                        }

                        cbFilterUser.DataSource = users;
                        cbFilterUser.DisplayMember = "UserName";
                        cbFilterUser.ValueMember = "UserID";
                        cbFilterUser.SelectedIndex = UserPositionIndex;
                    }
                    {
                        var users = (from m in Database.Messages
                                     join u in Database.Users on m.UserID equals u.UserID
                                     where m.JournalTypeID == parameters.JournalTypeID && m.IsPinned
                                     select u).Distinct().ToList();
                        users.Insert(0, new JournalDB.User() { UserID = 0, UserName = "-" });
                        int savedUserID = 0;
                        try
                        {
                            if (cbFilterUserPinned.SelectedValue != null)
                                savedUserID = (int)cbFilterUserPinned.SelectedValue;
                        }
                        catch { }

                        int UserPositionIndex = 0;
                        if (savedUserID != 0)
                        {
                            UserPositionIndex = users.FindIndex(u => u.UserID == savedUserID);
                        }
                        cbFilterUserPinned.DataSource = users;
                        cbFilterUserPinned.DisplayMember = "UserName";
                        cbFilterUserPinned.ValueMember = "UserID";
                        cbFilterUserPinned.SelectedIndex = UserPositionIndex;
                    }
                    Log("combos", sw);

                    tlpMessagesPermanent.PerformLayout();
                    tlpMessagesCurrent.PerformLayout(); Log("PerformLayout", sw);
                    // Восстанавливаем позицию прокрутки
                    tlpMessagesCurrent.VerticalScroll.Value = Math.Min(scrollPosition, tlpMessagesCurrent.VerticalScroll.Maximum);
                    if (newMsgID != null)
                    {
                        SetFocused(newMsgID);
                        newMsgID = null;
                    }
                    else
                    {
                        SetFocused(focusedMessage);
                    }
                }
            }
            finally
            {

                Cursor = Cursors.Default;
            }

        }

        private void ResizeLayoutControls()
        {
            ResizeAll(tlpMessagesCurrent);
            ResizeAll(tlpMessagesPermanent);
        }

        private void SetFocused(int? msgID)
        {
            if (msgID == null) return;
            for (int i = 0; i < tlpMessagesCurrent.Controls.Count; i++)
            {
                if (tlpMessagesCurrent.Controls[i] is MessageRecordControl mc)
                {
                    if (mc.MessageID == msgID)
                    {
                        tlpMessagesCurrent.PerformLayout();
                        tlpMessagesCurrent.ScrollControlIntoView(tlpMessagesCurrent.Controls[i]);

                        tlpMessagesCurrent.Controls[i].Focus();
                        break;
                    }
                }
            }
        }
        private int? GetFocused()
        {
            for (int i = 0; i < tlpMessagesCurrent.Controls.Count; i++)
            {
                if (tlpMessagesCurrent.Controls[i].Focused)
                {
                    if (tlpMessagesCurrent.Controls[i] is MessageRecordControl mc)
                    {
                        return mc.MessageID;
                    }
                }
            }
            return null;
        }



        private void FillList(ref TableLayoutPanel layoutPanel, List<JournalDB.Message> messagelist, bool pinned)
        {
            var sw = Stopwatch.StartNew();
            var now = DateTime.Now;
            layoutPanel.SuspendLayout();

            // Список существующих MessageRecordControl по ID
            var existingMessages = layoutPanel.Controls
                .OfType<MessageRecordControl>()
                .ToDictionary(m => m.MessageID);

            // Список контролов, которые будем оставлять
            var usedControls = new HashSet<Control>();

            // Новый порядок элементов
            var newControls = new List<Control>();

            // Группировка по сменам
            var messageGroups = messagelist
                .Where(m => m.IsPinned == pinned)
                .OrderByDescending(m => m.CreatingDate)
                .GroupBy(m => new { m.Shift.ShiftDate, m.Shift.IsNight });
            Log("   - shift group", sw);
            foreach (var msgGroup in messageGroups)
            {
                var shift = new Shift(msgGroup.Key.ShiftDate, msgGroup.Key.IsNight);

                // Заголовок смены
                if (!pinned)
                {
                    var dateLabel = new Label
                    {
                        Text = parameters.ProductionShiftActive
                            ? $"Смена {shift.GetShiftNumber()}: {shift.ShiftDate:dd-MM-yyyy} {(shift.IsNight ? "Н" : "Д")}"
                            : $"Дата: {shift.ShiftDate:dd-MM-yyyy}",
                        BackColor = CurrentPalette.BackgroundDateLabel,
                        TextAlign = ContentAlignment.MiddleCenter,
                        Height = 36,
                        Margin = DateLabelMargin,
                        Font = DateLabelFont,
                        AutoSize = true,
                        Dock = DockStyle.Top
                    };
                    newControls.Add(dateLabel);
                }
                Log($"   - group:{msgGroup.Key.ShiftDate.ToShortDateString()}{(msgGroup.Key.IsNight ? "Н" : "Д")}", sw);
                foreach (var msg in msgGroup)
                {
                    MessageRecordControl mrControl;

                    if (existingMessages.TryGetValue(msg.MessageID, out var existingControl))
                    {
                        // Используем существующий
                        mrControl = existingControl;
                        mrControl.UpdateFrom(msg);
                    }
                    else
                    {
                        // Создаём новый
                        mrControl = new MessageRecordControl(msg, pinned, CurrentPalette);
                        mrControl.OnDelete += MrControl_OnDeleteRecord;
                        mrControl.OnChange += MrControl_OnChange;
                    }

                    // Обновление свойств
                    var msgShift = new Shift(msg.CreatingDate);
                    var canWrite = msg.UserID == parameters.UserID
                                   && AllowWrite
                                   && (
                                       pinned
                                       ||
                                       (
                                          parameters.ProductionShiftActive
                                          ? msgShift.GetShiftStartDateTime() < now
                                            && msgShift.NextShift().GetShiftStartDateTime().AddMinutes(AllowToEditRecordAfterShift) > now
                                          : msg.CreatingDate.Date == now.Date)
                                       );

                    mrControl.ReadOnly = !canWrite;
                    mrControl.AllowedToPin = AllowPin;
                    mrControl.Margin = MessagePadding;

                    newControls.Add(mrControl);
                    usedControls.Add(mrControl);
                    Log($"   - message: {msg.MessageID}", sw);
                }
            }
            Log("   - groups", sw);
            // Удаляем старые контролы, которых больше нет
            foreach (Control ctrl in layoutPanel.Controls.Cast<Control>().ToList())
            {
                if (!usedControls.Contains(ctrl))
                {
                    ctrl.Dispose();
                }
            }
            Log("   - starting rebuild panel", sw);

            RebuildLayoutPanel(ref layoutPanel, newControls);
            Log("   - rebuild panel", sw);
        }
        private void RebuildLayoutPanel(ref TableLayoutPanel LayoutPnl, List<Control> newControls)
        {
            var sw = Stopwatch.StartNew();
            var oldPanel = LayoutPnl;
            var parent = LayoutPnl.Parent;
            var index = parent.Controls.GetChildIndex(LayoutPnl);

            // Создаём новый TableLayoutPanel с теми же параметрами
            var newPanel = new TableLayoutPanel
            {
                Dock = LayoutPnl.Dock,
                AutoScroll = LayoutPnl.AutoScroll,
                BackColor = LayoutPnl.BackColor,
                ColumnCount = LayoutPnl.ColumnCount,
                GrowStyle = TableLayoutPanelGrowStyle.AddRows
            };

            // Заполняем контролами
            newPanel.SuspendLayout();
            int row = 0;
            foreach (var ctrl in newControls)
            {
                newPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                newPanel.Controls.Add(ctrl, 0, row++);
            }
            Log("      - add controls", sw);
            newPanel.ResumeLayout(true);
            Log("      - ResumeLayout", sw);
            // Заменяем старую панель на новую
            parent.Controls.RemoveAt(index);
            Log("      - remove at index", sw);
            parent.Controls.Add(newPanel);
            Log("      - add panel", sw);
            parent.Controls.SetChildIndex(newPanel, index);
            Log("      - Set child index", sw);
            oldPanel.Dispose();            // новое
            // Можно сохранить ссылку, если layoutPanel — это поле класса
            LayoutPnl = newPanel;
        }

        private void MrControl_OnChange(MessageRecordControl sender, int MessageID)
        {
            Refresh();
        }

        private void btnCreateMessage_Click(object sender, EventArgs e)
        {
            if (!AllowWrite) return;
            using (var Database = new DB())
            {
                var newMsg = new JournalDB.Message() { UserID = parameters.UserID, JournalTypeID = parameters.JournalTypeID, CreatingDate = DateTime.Now };
                Database.Messages.Add(newMsg);
                Database.SaveChanges();
                newMsgID = newMsg.MessageID;
            }
            Refresh();
        }
        private void MrControl_OnDeleteRecord(MessageRecordControl sender, int MessageID)
        {
            using (var Database = new DB())
            {
                var CurrentMessage = Database.Messages.First(m => m.MessageID == MessageID);
                var files = Database.MessageFiles.Where(airf => airf.MessageID == MessageID).ToList();
                for (int i = 0; i < files.Count; i++)
                {
                    try
                    {
                        Database.MessageFiles.Remove(files[i]);
                    }
                    catch { }
                }
                try
                {
                    Database.Messages.Remove(CurrentMessage);
                }
                catch { }
                if (tlpMessagesPermanent.Controls.Contains(sender))
                    tlpMessagesPermanent.Controls.Remove(sender);
                if (tlpMessagesCurrent.Controls.Contains(sender))
                    tlpMessagesCurrent.Controls.Remove(sender);
                Database.ChangeTracker.DetectChanges();
                foreach (var entry in Database.ChangeTracker.Entries<JournalDB.Message>())
                {
                }
                if (Database.Entry(CurrentMessage).State != System.Data.Entity.EntityState.Deleted)
                    Database.Entry(CurrentMessage).State = System.Data.Entity.EntityState.Deleted;
                for (int i = 0; i < files.Count; i++)
                {
                    if (Database.Entry(files[i]).State != System.Data.Entity.EntityState.Deleted)
                        Database.Entry(files[i]).State = System.Data.Entity.EntityState.Deleted;
                }
                Database.SaveChanges();
            }
            Refresh();
        }

        protected List<JournalDB.Message> GetUserMessagesID()
        {
            using (var Database = new DB())
            {
                return Database.Messages.Where(m => m.UserID == parameters.UserID && m.JournalTypeID == parameters.JournalTypeID).ToList();
            }
        }
        protected List<JournalDB.Message> GetPinnedMessagesID()
        {
            using (var Database = new DB())
            {
                return Database.Messages.Where(m => m.UserID == parameters.UserID && m.JournalTypeID == parameters.JournalTypeID).ToList();
            }
        }
        public class Parameters
        {
            public int JournalTypeID;
            public int UserID;
            public bool ProductionShiftActive;
        }

        public void ResizeAll(TableLayoutPanel tlpPanel)
        {
            if (tlpPanel == null) return;
            foreach (Control ctrl in tlpPanel.Controls)
            {
                if (ctrl is MessageRecordControl mrc)
                {
                    mrc.SetControlHeightByCurrectText();
                }
                ctrl.Size = new Size(tlpPanel.Size.Width - ctrl.Margin.Left - ctrl.Margin.Right, ctrl.Size.Height);
            }
        }

        private void tlpMessages_Resize(object sender, EventArgs e)
        {
            if (sender is TableLayoutPanel pnl)
            {
                ResizeAll(pnl);
            }
        }

        private void cbFullPinned_CheckedChanged(object sender, EventArgs e)
        {
            pnlFilterPermanent.Visible = cbFullPinned.Checked;
            dtpPermanentFrom.Value = DateTime.Now.AddDays(-90);
            dtpPermanentTo.Value = DateTime.Now;

            Refresh();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            Refresh();
        }




        internal class FilterParameters
        {
            public int UserID;
            public int ShiftNumber;
            public string ContainsText = string.Empty;
            public bool? IsFavorite;

        }

        private void cbPermanentCurrent_CheckedChanged(object sender, EventArgs e)
        {
            if (cbPermanentCurrent.Checked)
            {
                SaveSplitterPosition();
                ExpandSplitterPanel2();
            }
            else
            {
                if (IsSplitterPositionSaved())
                    RestoreSplitterPosition();
                else
                {
                    SetDefaultSplitterPosition();
                }

            }
        }

        private void SetDefaultSplitterPosition()
        {
            splitContainer1.SplitterDistance = splitContainer1.ClientSize.Width * 60 / 100;// 200;
        }

        private void SaveSplitterPosition()
        {
            SavedSplitterDistance = splitContainer1.SplitterDistance;

        }
        private void RestoreSplitterPosition()
        {
            splitContainer1.SplitterDistance = SavedSplitterDistance.Value;
            SavedSplitterDistance = null;

        }
        private bool IsSplitterPositionSaved()
        {
            return SavedSplitterDistance != null;
        }
        private void ExpandSplitterPanel2()
        {
            splitContainer1.SplitterDistance = 0;
        }


        private void splitContainer1_SplitterMoved(object sender, SplitterEventArgs e)
        {
            ResizeLayoutControls();
        }

        private void cbPermanentCurrent_Resize(object sender, EventArgs e)
        {
            ResizeLayoutControls();
        }

        private void splitContainer1_Resize(object sender, EventArgs e)
        {
            ResizeLayoutControls();
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            SelectedStartShift = new Shift(dtpSelectedStartDate.Value.Date, false);
            SelectedEndShiftIncluded = new Shift(dtpSelectedEndDateInclude.Value.Date, true);
            if (cbFilterShift.SelectedValue != null)
            {
                CurrentFilter.ShiftNumber = (int)cbFilterShift.SelectedValue;
            }
            if (cbFilterUser.SelectedValue != null)
            {
                CurrentFilter.UserID = (int)cbFilterUser.SelectedValue;
            }
            if (!String.IsNullOrWhiteSpace(txbTextSearch.Text))
            {
                CurrentFilter.ContainsText = txbTextSearch.Text;
            }
            else { CurrentFilter.ContainsText = string.Empty; }


            switch (cbFilterFavorite.SelectedIndex)
            {
                case 0:
                    CurrentFilter.IsFavorite = null;
                    break;
                case 1:
                    CurrentFilter.IsFavorite = true;
                    break;
                case 2:
                    CurrentFilter.IsFavorite = false;
                    break;
            }

            Refresh();
        }

        private void btnPinnedSearch_Click(object sender, EventArgs e)
        {
            if (cbFilterUserPinned.SelectedValue != null)
            {
                PinnedFilter.UserID = (int)cbFilterUserPinned.SelectedValue;
            }
            Refresh();

        }
    }

}
