// Хардкор-проект №64. Окно эмулятора (WinForms): экран, ввод, цикл 60 Гц.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Emulator8080
{
    public class MainForm : Form
    {
        private readonly InvadersMachine machine = new InvadersMachine();
        private readonly Bitmap frame = new Bitmap(InvadersMachine.ScreenW, InvadersMachine.ScreenH, PixelFormat.Format32bppArgb);
        private readonly int[] pixels = new int[InvadersMachine.ScreenW * InvadersMachine.ScreenH];
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private const int ScaleFactor = 2;
        private bool romLoaded = false;

        public MainForm()
        {
            Text = "Space Invaders — эмулятор Intel 8080 (вариант 64)";
            ClientSize = new Size(InvadersMachine.ScreenW * ScaleFactor, InvadersMachine.ScreenH * ScaleFactor);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            DoubleBuffered = true;
            BackColor = Color.Black;
            KeyPreview = true;

            machine.Cpu.Reset();
            TryLoadRoms();

            timer.Interval = 16; // ~60 Гц
            timer.Tick += OnTick;
            timer.Start();

            KeyDown += (s, e) => HandleKey(e.KeyCode, true);
            KeyUp   += (s, e) => HandleKey(e.KeyCode, false);
        }

        private void TryLoadRoms()
        {
            // Ищем ROM в подпапке "roms" рядом с программой и в рабочем каталоге.
            string[] folders = { Path.Combine(AppContext.BaseDirectory, "roms"), "roms", "." };
            foreach (var f in folders)
            {
                if (machine.LoadInvadersRoms(f)) { romLoaded = true; return; }
            }
            romLoaded = false;
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (romLoaded)
            {
                machine.RunFrame();
                machine.RenderFrame(pixels);
                CopyPixelsToBitmap();
            }
            Invalidate();
        }

        private void CopyPixelsToBitmap()
        {
            var data = frame.LockBits(
                new Rectangle(0, 0, frame.Width, frame.Height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            frame.UnlockBits(data);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            e.Graphics.DrawImage(frame, 0, 0, ClientSize.Width, ClientSize.Height);

            if (!romLoaded)
            {
                string msg = "ROM Space Invaders не найден.\n\n" +
                             "Положите файлы invaders.h/.g/.f/.e\n" +
                             "в подпапку  roms/  рядом с программой.\n\n" +
                             "(ROM — собственность Taito, в проект не включён.)";
                using var font = new Font("Consolas", 11);
                e.Graphics.DrawString(msg, font, Brushes.Lime, 12, 20);
            }
        }

        // Управление: монета — C, старт 1P — Enter, влево/вправо — стрелки, огонь — пробел.
        private void HandleKey(Keys key, bool down)
        {
            switch (key)
            {
                case Keys.C:      machine.SetInput(0, down); break; // COIN
                case Keys.Enter:  machine.SetInput(2, down); break; // 1P START
                case Keys.Space:  machine.SetInput(4, down); break; // FIRE
                case Keys.Left:   machine.SetInput(5, down); break; // LEFT
                case Keys.Right:  machine.SetInput(6, down); break; // RIGHT
            }
        }
    }
}
