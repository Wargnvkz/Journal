using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.IO;
using JournalDB;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using System.Data.Entity;
using JournalApp.Classes;

namespace JournalApp.UserControls
{
    public partial class MessageRecordControl : UserControl
    {
        [DllImport("user32.dll")]
        static extern bool HideCaret(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool ShowCaret(IntPtr hWnd);
        // Импорт SendMessage из user32.dll
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        // Константа для WM_MOUSEWHEEL
        private const int WM_MOUSEWHEEL = 0x020A;


        public delegate void OnMessageRecordEvent(MessageRecordControl sender, int MessageID);
        public int MessageID { get; private set; }
        private ImageList imageList;
        bool isRefreshing = false;
        bool _ReadOnly = false;
        public event OnMessageRecordEvent OnDelete;
        public event OnMessageRecordEvent OnChange;
        ThemePalette CurrentPalette;

        private System.Windows.Forms.Timer saveTimer;
        private const int SaveDelayMs = 1000; // 1 секунда после последнего ввода
        private System.Windows.Forms.Timer hideCheckTimer;
        bool IsSaved
        {
            get { return lblSavedSign.Visible; }
            set { lblSavedSign.Visible = value; }
        }
        public bool ReadOnly
        {
            get => _ReadOnly;
            set
            {
                _ReadOnly = value;
                VisualizeReadonlyStatus(_ReadOnly);
            }
        }
        private bool _AllowedToPin;
        public bool AllowedToPin
        {
            get => _AllowedToPin;
            set
            {
                _AllowedToPin = value;
                VisualizePinStatus(_AllowedToPin);
            }
        }
        public MessageRecordControl(JournalDB.Message msg, bool isPinned, ThemePalette palette, bool isFavorite = false)
        {
            InitializeComponent();
            MessageID = msg.MessageID;

            CurrentPalette = palette;
            InitNoteControls(); // до Refresh(): он уже пересчитывает высоту
            txbText.Font = isPinned ? palette.PinnedMessageFont : palette.MessageFont;
            txbText.ForeColor = palette.TextPrimary;
            txbText.GotFocus += TxbText_GotFocus;
            txbText.MouseWheel += TxbText_MouseWheel;
            lblUser.ForeColor = palette.TextSecondary;
            lblDateTimeCreate.ForeColor = palette.TextSecondary;
            lblUser.Font = palette.SecondaryTextFont;
            lblDateTimeCreate.Font = palette.SecondaryTextFont;
            BackColor = isPinned ? palette.BackgroundPinnedMessage : palette.BackgroundMessage;

            imageList = new ImageList
            {
                ImageSize = new Size(32, 32) // Размер иконок
            };
            Refresh();

            saveTimer = new System.Windows.Forms.Timer();
            saveTimer.Interval = SaveDelayMs;
            saveTimer.Tick += SaveTimer_Tick;
            LoadNote(); // звёздочку и заметку берём из базы (параметр isFavorite больше не нужен)

            // при изменении ширины окна меняются переносы строк
            int lastWidth = Width;
            SizeChanged += (s, e) =>
            {
                if (Width == lastWidth) return;
                lastWidth = Width;
                SetControlHeightByCurrectText();
                Invalidate();
            };
        }

        // ---------- Личная заметка ----------
        private Label lblNote;
        private System.Windows.Forms.TextBox txbNote;
        private System.Windows.Forms.Timer noteTimer;
        private bool isLoadingNote;

        private void InitNoteControls()
        {
            lblNote = new Label
            {
                AutoSize = true,
                Text = "🔒 Моя заметка (видна только вам)",
                ForeColor = CurrentPalette.TextSecondary,
                Left = txbText.Left,
                Visible = false
            };
            txbNote = new System.Windows.Forms.TextBox
            {
                Multiline = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(255, 248, 225),
                ForeColor = Color.Black,
                Font = CurrentPalette.MessageFont,
                Left = txbText.Left,
                Width = txbText.Width,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Visible = false
            };
            Controls.Add(lblNote);
            Controls.Add(txbNote);

            noteTimer = new System.Windows.Forms.Timer { Interval = SaveDelayMs };
            noteTimer.Tick += (s, e) => { SaveFavorite(); ShowCheckmark(); };

            txbNote.TextChanged += (s, e) =>
            {
                if (isLoadingNote) return;
                SetControlHeightByCurrectText();
                lblSavedSign.Visible = true;
                lblSavedSign.Text = "Изменено";
                noteTimer.Stop();
                noteTimer.Start();
            };
            txbNote.Leave += (s, e) =>
            {
                if (noteTimer.Enabled) { SaveFavorite(); ShowCheckmark(); }
                // ActiveControl ещё не сменился, поэтому пересчитываем чуть позже
                if (IsHandleCreated) BeginInvoke((Action)SetControlHeightByCurrectText);
            };
            txbNote.MouseWheel += TxbText_MouseWheel;
        }

        private void LoadNote()
        {
            isLoadingNote = true;
            try
            {
                using (var Database = new DB())
                {
                    var fav = Database.Favorites.FirstOrDefault(f => f.UserID == CurrentUser.UserID && f.MessageID == MessageID);
                    cbFavorite.Checked = fav?.IsFavorite ?? false;
                    txbNote.Text = fav?.Note ?? "";
                }
                ShowFavoriteStatus(cbFavorite.Checked);
                SetControlHeightByCurrectText();
            }
            finally
            {
                isLoadingNote = false;
            }
        }

        private void SaveFavorite()
        {
            noteTimer.Stop();
            using (var Database = new DB())
            {
                var fav = Database.Favorites.FirstOrDefault(f => f.UserID == CurrentUser.UserID && f.MessageID == MessageID);
                bool needed = cbFavorite.Checked || !string.IsNullOrWhiteSpace(txbNote.Text);

                if (!needed)
                {
                    if (fav != null) Database.Favorites.Remove(fav);
                }
                else
                {
                    if (fav == null)
                    {
                        fav = new JournalDB.Favorite() { UserID = CurrentUser.UserID, MessageID = MessageID };
                        Database.Favorites.Add(fav);
                    }
                    fav.IsFavorite = cbFavorite.Checked;
                    fav.Note = txbNote.Text;
                }
                Database.SaveChanges();
            }
        }

        private static int MeasureTextBoxHeight(System.Windows.Forms.TextBox box, int minHeight)
        {
            string text = box.Text;
            // пустую последнюю строку MeasureText не считает
            if (text.Length == 0 || text.EndsWith("\n")) text += "x";
            Size size = TextRenderer.MeasureText(text, box.Font,
                new Size(box.ClientSize.Width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            return Math.Max(size.Height + 10, minHeight);
        }

        private void TxbText_MouseWheel(object? sender, MouseEventArgs e)
        {
            // Передаём событие родителю (UserControl или TableLayoutPanel)
            if (this.Parent != null)
            {
                // Формируем параметры для WM_MOUSEWHEEL
                IntPtr wParam = (IntPtr)(((e.Delta << 16) | ((int)Control.ModifierKeys << 8))); // Delta и модификаторы
                IntPtr lParam = (IntPtr)(e.X | (e.Y << 16)); // Координаты мыши

                // Отправляем сообщение родителю (TableLayoutPanel)
                SendMessage(this.Parent.Handle, WM_MOUSEWHEEL, wParam, lParam);
            }
        }

        public override void Refresh()
        {
            base.Refresh();

            isRefreshing = true;
            try
            {
                using (var Database = new DB())
                {
                    var CurrentMessage = Database.Messages.First(m => m.MessageID == MessageID);
                    var userrec = Database.Users.Where(u => u.UserID == CurrentMessage.UserID).FirstOrDefault();
                    var username = userrec?.UserName ?? $"Неизвестно(UserID={CurrentMessage.UserID})";
                    lblUser.Text = username;
                    txbText.Text = CurrentMessage.MessageText;
                    lblDateTimeCreate.Text = CurrentMessage.CreatingDate.ToString("dd-MM-yyyy HH\\:mm\\:ss");
                    cbPin.Checked = CurrentMessage.IsPinned;

                    lvFiles.Items.Clear();
                    lvFiles.LargeImageList = imageList; // Привязываем ImageList к ListView
                    var files = Database.MessageFiles
                        .Where(airf => airf.MessageID == MessageID)
                        .Select(f => new { f.MessageFileID, f.Filename })
                        .ToList();
                    /*for (int i = 0; i < files.Count(); i++)
                    {
                        var fileName = String.IsNullOrWhiteSpace(files[i].Filename) ? $"{i}.jpg" : files[i].Filename;
                        Icon fileIcon = FileIconHelper.GetIconByExtension(Path.GetExtension(fileName));// Icon.ExtractAssociatedIcon(fileName);
                        if (fileIcon != null)
                        {
                            var bmpIcon = fileIcon.ToBitmap();
                            imageList.Images.Add(fileName, bmpIcon);
                        }
                        var lvi = new ListViewItem()
                        {
                            Text = fileName,
                            ImageKey = fileName
                        };
                        lvi.Tag = files[i].MessageFileID;
                        lvFiles.Items.Add(lvi);
                    }*/
                    for (int i = 0; i < files.Count; i++)
                    {
                        var fileName = string.IsNullOrWhiteSpace(files[i].Filename) ? $"{i}.jpg" : files[i].Filename;
                        var ext = Path.GetExtension(fileName).ToLowerInvariant();
                        var key = string.IsNullOrEmpty(ext) ? "_noext" : ext;

                        if (!imageList.Images.ContainsKey(key))
                            imageList.Images.Add(key, FileIconHelper.GetIconBitmapByExtension(ext));

                        lvFiles.Items.Add(new ListViewItem
                        {
                            Text = fileName,
                            ImageKey = key,
                            Tag = files[i].MessageFileID
                        });
                    }
                    SetElementsPosition();
                }
            }
            finally
            {
                isRefreshing = false;
            }

        }
        protected void SetElementsPosition()
        {
            /*if (lvFiles.Items.Count > 0)
            {
                lvFiles.Visible = true;
                txbText.Size = new Size(txbText.Size.Width, lvFiles.Top - txbText.Top - 7);
            }
            else
            {
                lvFiles.Visible = false;
                txbText.Size = new Size(txbText.Size.Width, this.ClientSize.Height - txbText.Top - 5);
            }*/
        }

        private void lvFiles_DragDrop(object sender, DragEventArgs e)
        {
            if (ReadOnly) return;
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files.Length > 0)
            {
                using (var Database = new DB())
                {
                    foreach (string filePath in files)
                    {
                        using (var file = File.OpenRead(filePath))
                        {
                            var newFile = new JournalDB.MessageFile() { MessageID = MessageID };
                            var data = new byte[file.Length];
                            file.Read(data, 0, data.Length);
                            newFile.Data = data;
                            newFile.Filename = Path.GetFileName(filePath);
                            Database.MessageFiles.Add(newFile);
                            Database.ChangeTracker.DetectChanges();
                            foreach (var entry in Database.ChangeTracker.Entries<JournalDB.MessageFile>())
                            {
                                //Console.WriteLine($"Состояние: {entry.State}"); // Должно быть Added
                            }
                            if (Database.Entry(newFile).State != System.Data.Entity.EntityState.Added)
                                Database.Entry(newFile).State = System.Data.Entity.EntityState.Added;
                            Database.SaveChanges();
                        }
                    }
                }
                Refresh();
            }

        }

        private void lvFiles_DragEnter(object sender, DragEventArgs e)
        {
            if (ReadOnly) return;

            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy; // Разрешаем копирование файлов
            }

        }

        private void txbText_TextChanged(object sender, EventArgs e)
        {
            // Вычисляем необходимый размер для текста
            SetControlHeightByCurrectText();
            if (ReadOnly) return;
            if (!isRefreshing)
            {
                lblSavedSign.Visible = true;
                lblSavedSign.Text = "Изменено";

                saveTimer.Stop();   // сбрасываем таймер, если пользователь ещё печатает
                saveTimer.Start();  // запускаем заново
            }
        }

        private void SaveTimer_Tick(object sender, EventArgs e)
        {
            saveTimer.Stop();

            using (var Database = new DB())
            {
                var message = Database.Messages.First(m => m.MessageID == MessageID);
                message.MessageText = txbText.Text;
                Database.SaveChanges();
            }
            ShowCheckmark();
            Refresh();
        }
        private void ShowCheckmark()
        {
            lblSavedSign.Visible = true;
            lblSavedSign.Text = "Сохранено";


            // Если таймер уже есть — перезапускаем
            if (hideCheckTimer == null)
            {
                hideCheckTimer = new System.Windows.Forms.Timer();
                hideCheckTimer.Interval = 10000; // 10 секунд
                hideCheckTimer.Tick += (s, e) =>
                {
                    lblSavedSign.Visible = false;
                    hideCheckTimer.Stop();
                };
            }
            else
            {
                hideCheckTimer.Stop(); // сбрасываем если уже тикал
            }

            hideCheckTimer.Start();
        }

        public void SetControlHeightByCurrectText()
        {
            // 1. основной текст
            txbText.Height = MeasureTextBoxHeight(txbText, 48);
            int bottom = txbText.Top + txbText.Height;

            // 2. заметка: есть звёздочка, есть текст или в ней сейчас курсор
            bool showNote = cbFavorite.Checked || txbNote.TextLength > 0 || txbNote.Focused;
            lblNote.Visible = showNote;
            txbNote.Visible = showNote;
            if (showNote)
            {
                lblNote.Top = bottom + 8;
                txbNote.Top = lblNote.Top + lblNote.PreferredHeight + 2;
                txbNote.Height = MeasureTextBoxHeight(txbNote, 30);
                bottom = txbNote.Top + txbNote.Height;
            }

            // 3. высота всего контрола
            this.Height = bottom + 16;
        }

        private void lvFiles_DoubleClick(object sender, EventArgs e)
        {
            if (lvFiles.SelectedItems.Count == 0) return; // Если ничего не выбрано, выходим

            ListViewItem item = lvFiles.SelectedItems[0];
            string fileName = item.Text; // Имя файла (из базы)
            int fileID = (int)item.Tag; // Имя файла (из базы)
            JournalDB.MessageFile? fileData = null;
            using (var Database = new DB())
            {
                // Получаем файл из базы
                fileData = Database.MessageFiles.FirstOrDefault(f => f.MessageFileID == fileID);
            }

            if (fileData == null)
            {
                MessageBox.Show("Файл не найден в базе!", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Создаём временный файл с нужным расширением
            string tempPath = Path.Combine(Path.GetTempPath(), fileName);
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    tempPath = Path.ChangeExtension(Path.GetTempFileName(), Path.GetExtension(tempPath));
                }
            }
            File.WriteAllBytes(tempPath, fileData.Data);

            // Открываем его через ассоциированное приложение
            try
            {
                Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка открытия файла: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void VisualizeReadonlyStatus(bool ReadOnly)
        {
            if (ReadOnly)
            {
                txbText.ReadOnly = true;
                txbText.BackColor = this.BackColor;
                txbText.BorderStyle = BorderStyle.None;
                lvFiles.BackColor = this.BackColor;
                lvFiles.BorderStyle = BorderStyle.None;
                btnDelete.Visible = false;
                tsmiDeleteFile.Enabled = false;
            }
            else
            {
                txbText.ReadOnly = false;
                txbText.BackColor = SystemColors.Window;
                txbText.BorderStyle = BorderStyle.FixedSingle;
                lvFiles.BackColor = this.BackColor;
                lvFiles.BorderStyle = BorderStyle.None;
                btnDelete.Visible = true;
                tsmiDeleteFile.Enabled = true;

            }
        }

        private void VisualizePinStatus(bool allowedToPin)
        {
            if (allowedToPin)
            {
                tsmiPinMessage.Enabled = true;
                cbPin.Visible = true;
            }
            else
            {
                tsmiPinMessage.Enabled = false;
                cbPin.Visible = false;

            }
        }
        private void TxbText_GotFocus(object? sender, EventArgs e)
        {
            if (_ReadOnly)
            {
                HideCaret(txbText.Handle);
                txbText.SelectionLength = 0;
                txbText.SelectionStart = 0;
            }
            else
            {
                ShowCaret(txbText.Handle);
                txbText.SelectionLength = 0;
                txbText.SelectionStart = txbText.Text.Length;
            }

        }

        public new void Focus()
        {
            if (!_ReadOnly)
                txbText.Focus();
        }

        private void btnDelete_Click(object sender, EventArgs e)
        {
            if (_ReadOnly) return;
            if (MessageBox.Show("Вы уверены, что хотите удалить эту запись?", "Подтвержение удаления", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                OnDelete(this, MessageID);
            }
        }

        private void lvFiles_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
            {
                if (_ReadOnly) return;
                DeleteSelectedFile();
            }
        }
        private void DeleteSelectedFile()
        {
            if (_ReadOnly) return;
            if (lvFiles.SelectedItems == null) return;
            var selectedFile = lvFiles.SelectedItems[0];
            if (MessageBox.Show($"Вы действительно хотите удалить файл {selectedFile.Text}", "Удаление", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                using (var Database = new DB())
                {
                    var fileID = (int)selectedFile.Tag;
                    var file = Database.MessageFiles.Local.Where(e => e.MessageFileID == fileID).FirstOrDefault();
                    if (file == null)
                    {
                        file = new JournalDB.MessageFile() { MessageFileID = fileID };
                        Database.MessageFiles.Attach(file);
                    }
                    Database.MessageFiles.Remove(file);
                    Database.SaveChanges();
                }
                Refresh();
            }
        }

        private void lvFiles_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                var focusedItem = lvFiles.FocusedItem;
                if (focusedItem != null && focusedItem.Bounds.Contains(e.Location))
                {
                    cmsFiles.Show(Cursor.Position);
                }
            }
        }

        private void tsmiDeleteFile_Click(object sender, EventArgs e)
        {
            if (_ReadOnly) return;
            DeleteSelectedFile();
        }

        private void tsmiPinMessage_Click(object sender, EventArgs e)
        {
            PinMessage();

        }

        private void cbPin_Click(object sender, EventArgs e)
        {
            PinMessage();
        }

        private void PinMessage()
        {

            var pinForm = new PinMessageForm();
            using (var Database = new DB())
            {
                var CurrentMessage = Database.Messages.First(m => m.MessageID == MessageID);

                pinForm.PinParameters = new PinMessageForm.PinnedMessageParameters()
                {

                    IsPinned = CurrentMessage.IsPinned,
                    StartPin = CurrentMessage.StartPin,
                    StopPin = CurrentMessage.StopPin
                };
            }
            if (pinForm.ShowDialog() == DialogResult.OK)
            {
                using (var Database = new DB())
                {
                    var CurrentMessage = Database.Messages.First(m => m.MessageID == MessageID);
                    CurrentMessage.IsPinned = pinForm.PinParameters.IsPinned;
                    CurrentMessage.StartPin = pinForm.PinParameters.StartPin;
                    CurrentMessage.StopPin = pinForm.PinParameters.StopPin;
                    Database.SaveChanges();
                }
                OnChange(this, MessageID);
                Refresh();
            }
        }

        public void UpdateFrom(JournalDB.Message msg)
        {
            isRefreshing = true;          // чтобы не запускать таймер сохранения
            try
            {
                if (txbText.Text != msg.MessageText && !txbText.Focused)
                    txbText.Text = msg.MessageText;
                cbPin.Checked = msg.IsPinned;
            }
            finally { isRefreshing = false; }
        }

        private void MessageRecordControl_Paint(object sender, PaintEventArgs e)
        {
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, CurrentPalette.MessageBorderColor, CurrentPalette.MessageBorderStyle);// ButtonBorderStyle.Solid);

            if (cbFavorite.Checked) // жёлтая полоска слева
            {
                using (var brush = new SolidBrush(Color.FromArgb(245, 179, 1)))
                    e.Graphics.FillRectangle(brush, 0, 0, 4, Height);
            }
        }

        private void FreeResources()
        {
            if (noteTimer.Enabled) SaveFavorite(); // не теряем недописанное
            noteTimer.Dispose();
            txbText.GotFocus -= TxbText_GotFocus;
            txbText.MouseWheel -= TxbText_MouseWheel;
            imageList.Dispose();
        }

        private void cbFavorite_CheckedChanged(object sender, EventArgs e)
        {
            ShowFavoriteStatus(cbFavorite.Checked);
            if (isLoadingNote) return;

            SaveFavorite();
            SetControlHeightByCurrectText();
            Invalidate();
            if (cbFavorite.Checked) txbNote.Focus();
        }
        public void ShowFavoriteStatus(bool isFavorite)
        {
            if (isFavorite)
            {
                cbFavorite.Image = Properties.Resources.favorite_checked;
                cbFavorite.ImageAlign = ContentAlignment.MiddleCenter;
            }
            else
            {
                cbFavorite.Image = Properties.Resources.favorite_unchecked;
                cbFavorite.ImageAlign = ContentAlignment.MiddleCenter;
            }
        }
    }

    /*public static class FileIconHelper
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        private const uint SHGFI_ICON = 0x100; // Получить иконку
        private const uint SHGFI_USEFILEATTRIBUTES = 0x10; // Использовать расширение вместо реального файла

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        public static Icon GetIconByExtension(string extension)
        {
            SHFILEINFO shinfo = new SHFILEINFO();
            IntPtr hImg = SHGetFileInfo(extension, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), SHGFI_ICON | SHGFI_USEFILEATTRIBUTES);

            if (hImg != IntPtr.Zero)
            {
                return Icon.FromHandle(shinfo.hIcon);
            }
            return SystemIcons.Application; // Если иконку не нашли, даём стандартную
        }
    }*/
    public static class FileIconHelper
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private const uint SHGFI_ICON = 0x100;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x10;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        private static readonly Dictionary<string, Bitmap> _cache = new Dictionary<string, Bitmap>();

        public static Bitmap GetIconBitmapByExtension(string extension)
        {
            extension = (extension ?? "").ToLowerInvariant();
            if (_cache.TryGetValue(extension, out var cached)) return cached;

            var shinfo = new SHFILEINFO();
            IntPtr res = SHGetFileInfo(extension, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo),
                                       SHGFI_ICON | SHGFI_USEFILEATTRIBUTES);
            Bitmap bmp;
            if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
            {
                try { using (var icon = Icon.FromHandle(shinfo.hIcon)) bmp = icon.ToBitmap(); }
                finally { DestroyIcon(shinfo.hIcon); }
            }
            else
            {
                bmp = SystemIcons.Application.ToBitmap();
            }
            _cache[extension] = bmp;
            return bmp;
        }
    }
}