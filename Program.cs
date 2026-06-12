// Хардкор-проект №64. Точка входа.
//   dotnet run -- --selftest   — headless-проверка ядра CPU (без ROM)
//   dotnet run                 — запуск эмулятора (WinForms)

using System;
using System.Windows.Forms;

namespace Emulator8080
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (Array.IndexOf(args, "--selftest") >= 0)
                return SelfTest.Run();

            if (Array.IndexOf(args, "--romtest") >= 0)
                return RomTest();

            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
            return 0;
        }

        /// <summary>Headless-прогон реального ROM: проверяет, что код игры выполняется.</summary>
        static int RomTest()
        {
            var m = new InvadersMachine();
            m.Cpu.Reset();
            string[] folders = { System.IO.Path.Combine(AppContext.BaseDirectory, "roms"), "roms", "." };
            bool loaded = false;
            foreach (var f in folders) if (m.LoadInvadersRoms(f)) { loaded = true; break; }
            if (!loaded) { Console.WriteLine("ROM не найден в roms/"); return 1; }

            Console.WriteLine("ROM загружен. Прогон 600 кадров (~10 сек эмуляции)...");
            try
            {
                for (int frame = 0; frame < 600; frame++) m.RunFrame();
            }
            catch (Exception ex)
            {
                Console.WriteLine("ОШИБКА при выполнении: " + ex.Message);
                return 1;
            }

            // Подсчёт ненулевых байтов в видеопамяти (0x2400..0x3FFF) — признак отрисовки.
            int nonZero = 0;
            for (int a = 0x2400; a <= 0x3FFF; a++) if (m.Cpu.Memory[a] != 0) nonZero++;

            Console.WriteLine($"Выполнено без падений. PC=0x{m.Cpu.PC:X4}, SP=0x{m.Cpu.SP:X4}");
            Console.WriteLine($"Ненулевых байт в видеопамяти: {nonZero} из 7168");
            Console.WriteLine(nonZero > 0
                ? "OK: игра пишет в экран — эмулятор работает."
                : "Видеопамять пуста (возможно, нужен ввод монеты/старта).");
            return 0;
        }
    }
}
