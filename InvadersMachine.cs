// Хардкор-проект №64. Машинный слой Space Invaders (Taito, 1978).
// Карта памяти, аппаратный 16-битный шифт-регистр, порты IN/OUT,
// прерывания RST 1 (середина кадра) и RST 2 (конец кадра), видеобуфер.

using System;
using System.IO;

namespace Emulator8080
{
    public class InvadersMachine
    {
        public Cpu8080 Cpu = new Cpu8080();

        // ---- аппаратный шифт-регистр ----
        private byte shift0;       // младший байт
        private byte shift1;       // старший байт
        private byte shiftOffset;  // смещение 0..7 (порт 0x02)

        // ---- состояние портов ввода ----
        // port1: COIN, 2P/1P start, FIRE, LEFT, RIGHT (1P)
        public byte Port1 = 0x08;  // бит3 обычно 1
        // port2: DIP-переключатели + управление 2P
        public byte Port2 = 0x00;

        // Параметры тайминга: 2 МГц, 60 Гц => 33333 такта на кадр.
        public const int CyclesPerFrame = 33333;
        public const int CyclesPerHalfFrame = CyclesPerFrame / 2;

        public InvadersMachine()
        {
            Cpu.InPort = HandleIn;
            Cpu.OutPort = HandleOut;
        }

        /// <summary>Загрузка ROM-набора Space Invaders по карте памяти.</summary>
        /// invaders.h -> 0x0000, invaders.g -> 0x0800,
        /// invaders.f -> 0x1000, invaders.e -> 0x1800 (всего 8 КБ ПЗУ).
        public bool LoadInvadersRoms(string folder)
        {
            if (!Directory.Exists(folder)) return false;

            // Вариант 1: четыре отдельных файла invaders.h/.g/.f/.e
            string[] parts = { "invaders.h", "invaders.g", "invaders.f", "invaders.e" };
            if (Array.TrueForAll(parts, p => File.Exists(Path.Combine(folder, p))))
            {
                ushort addr = 0;
                foreach (var p in parts)
                {
                    byte[] data = File.ReadAllBytes(Path.Combine(folder, p));
                    Array.Copy(data, 0, Cpu.Memory, addr, data.Length);
                    addr += (ushort)data.Length;
                }
                return true;
            }

            // Вариант 2: один склеенный файл 8 КБ (invaders.rom / invaders.bin / invaders)
            foreach (var name in new[] { "invaders.rom", "invaders.bin", "invaders", "invaders.concat" })
            {
                string path = Path.Combine(folder, name);
                if (File.Exists(path))
                {
                    byte[] data = File.ReadAllBytes(path);
                    Array.Copy(data, 0, Cpu.Memory, 0, Math.Min(data.Length, 0x2000));
                    return true;
                }
            }

            return false;
        }

        /// <summary>Загрузка единого ROM-файла по заданному адресу.</summary>
        public void LoadFlat(string path, ushort addr)
        {
            byte[] data = File.ReadAllBytes(path);
            Array.Copy(data, 0, Cpu.Memory, addr, data.Length);
        }

        // ---- обработка портов ----
        private byte HandleIn(byte port)
        {
            switch (port)
            {
                case 0: return 0x0E;     // не используется игрой
                case 1: return Port1;    // монета, старт, управление 1P
                case 2: return Port2;    // DIP + управление 2P
                case 3:                  // чтение результата шифт-регистра
                    {
                        ushort v = (ushort)((shift1 << 8) | shift0);
                        return (byte)((v >> (8 - shiftOffset)) & 0xFF);
                    }
                default: return 0;
            }
        }

        private void HandleOut(byte port, byte value)
        {
            switch (port)
            {
                case 2: shiftOffset = (byte)(value & 0x07); break;  // задать смещение
                case 4: shift0 = shift1; shift1 = value; break;     // задвинуть новый байт
                case 3: case 5: SoundPort?.Invoke(port, value); break; // звук
                case 6: break;                                      // watchdog
            }
        }

        /// <summary>Колбэк для звука (порты 3 и 5). Может быть null.</summary>
        public Action<byte, byte> SoundPort;

        /// <summary>Выполнить такты CPU до достижения цели.</summary>
        private void RunCycles(int target)
        {
            int done = 0;
            while (done < target)
                done += Cpu.Step();
        }

        /// <summary>
        /// Выполнить один кадр 60 Гц: половина тактов -> RST 1,
        /// вторая половина -> RST 2.
        /// </summary>
        public void RunFrame()
        {
            RunCycles(CyclesPerHalfFrame);
            Cpu.Interrupt(1);   // прерывание середины кадра
            RunCycles(CyclesPerHalfFrame);
            Cpu.Interrupt(2);   // прерывание конца кадра (VBLANK)
        }

        // ---- видео ----
        public const int ScreenW = 224; // ширина (после поворота)
        public const int ScreenH = 256; // высота
        private const ushort VideoBase = 0x2400;

        /// <summary>
        /// Формирует кадр 224x256 (ARGB) из видеопамяти 256x224 (1 бит/пиксель),
        /// разворачивая изображение на 90° против часовой стрелки.
        /// Применяет цветовые «полосы» оригинального автомата.
        /// </summary>
        public void RenderFrame(int[] argb)
        {
            // Видеопамять: 224 строки по 32 байта (256 бит = 256 пикселей вертикали оригинала).
            // 0x2400 + col*32 + byteRow, бит -> один пиксель. Итого 224*32 = 7168 байт.
            for (int col = 0; col < 224; col++)
            {
                for (int byteRow = 0; byteRow < 32; byteRow++)
                {
                    byte b = Cpu.Memory[VideoBase + col * 32 + byteRow];
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int j = byteRow * 8 + bit;              // 0..255 (вертикаль исходника)
                        bool on = (b & (1 << bit)) != 0;

                        // Поворот на 90° против часовой стрелки:
                        int screenX = col;                      // 0..223
                        int screenY = 255 - j;                  // 0..255

                        int color = on ? ColorFor(screenY) : unchecked((int)0xFF000000);
                        argb[screenY * ScreenW + screenX] = color;
                    }
                }
            }
        }

        // Цветовые «полосы» оригинального экрана (приблизительно).
        private static int ColorFor(int screenY)
        {
            if (screenY >= 32 && screenY < 64)  return unchecked((int)0xFFFF0000); // красная зона (НЛО)
            if (screenY >= 184 && screenY < 240) return unchecked((int)0xFF00FF00); // зелёная (игрок, базы)
            return unchecked((int)0xFFFFFFFF);                                       // белый
        }

        // ---- ввод (биты порта 1 / порта 2) ----
        // Раскладка порта 1: бит0 COIN, бит2 1P START, бит4 FIRE, бит5 LEFT, бит6 RIGHT.
        public void SetInput(int bit, bool pressed, bool port2 = false)
        {
            if (port2)
            {
                if (pressed) Port2 |= (byte)(1 << bit); else Port2 &= (byte)~(1 << bit);
            }
            else
            {
                if (pressed) Port1 |= (byte)(1 << bit); else Port1 &= (byte)~(1 << bit);
            }
        }
    }
}
