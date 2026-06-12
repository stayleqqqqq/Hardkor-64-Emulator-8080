// Хардкор-проект №64. Самопроверка ядра 8080 (без копирайтных ROM).
// Прогоняет короткие машинные программы и сверяет регистры/флаги.
// Запуск: dotnet run -- --selftest

using System;

namespace Emulator8080
{
    public static class SelfTest
    {
        static int passed = 0, failed = 0;

        static void Check(string name, bool ok)
        {
            if (ok) { passed++; Console.WriteLine($"  [PASS] {name}"); }
            else    { failed++; Console.WriteLine($"  [FAIL] {name}"); }
        }

        // Загружает программу с адреса 0 и выполняет до HLT (или лимита шагов).
        static Cpu8080 Run(params byte[] program)
        {
            var cpu = new Cpu8080();
            cpu.Reset();
            Array.Copy(program, 0, cpu.Memory, 0, program.Length);
            for (int i = 0; i < 100000 && !cpu.Halted; i++)
                cpu.Step();
            return cpu;
        }

        public static int Run()
        {
            Console.WriteLine("=== Самопроверка ядра Intel 8080 ===\n");

            // 1. ADD и флаг AC (контрольный вопрос: A=0x0F, B=0x01)
            // MVI A,0x0F; MVI B,0x01; ADD B; HLT
            var c1 = Run(0x3E, 0x0F, 0x06, 0x01, 0x80, 0x76);
            Check("ADD: 0x0F+0x01=0x10", c1.A == 0x10);
            Check("ADD: флаг AC установлен (перенос из бита 3)", c1.FlagAC);
            Check("ADD: флаг Z сброшен", !c1.FlagZ);

            // 2. Перенос (CY) и ноль (Z): MVI A,0xFF; ADI 0x01; HLT
            var c2 = Run(0x3E, 0xFF, 0xC6, 0x01, 0x76);
            Check("ADI: 0xFF+0x01=0x00", c2.A == 0x00);
            Check("ADI: флаг CY установлен", c2.FlagCY);
            Check("ADI: флаг Z установлен", c2.FlagZ);

            // 3. Вычитание с заёмом: MVI A,0x05; SUI 0x10; HLT
            var c3 = Run(0x3E, 0x05, 0xD6, 0x10, 0x76);
            Check("SUI: заём -> CY установлен", c3.FlagCY);
            Check("SUI: 0x05-0x10=0xF5", c3.A == 0xF5);

            // 4. DAA (BCD): 0x19 + 0x28 = 0x47 (десятичные 19+28=47)
            // MVI A,0x19; ADI 0x28; DAA; HLT
            var c4 = Run(0x3E, 0x19, 0xC6, 0x28, 0x27, 0x76);
            Check("DAA: BCD 19+28=47 -> A=0x47", c4.A == 0x47);
            Check("DAA: CY сброшен", !c4.FlagCY);

            // 5. Логика: MVI A,0xF0; ANI 0x0F; HLT -> 0x00, Z=1, CY=0
            var c5 = Run(0x3E, 0xF0, 0xE6, 0x0F, 0x76);
            Check("ANI: 0xF0 & 0x0F = 0x00", c5.A == 0x00 && c5.FlagZ && !c5.FlagCY);

            // 6. XRA A обнуляет аккумулятор: MVI A,0xAB; XRA A; HLT
            var c6 = Run(0x3E, 0xAB, 0xAF, 0x76);
            Check("XRA A: A=0, Z=1", c6.A == 0 && c6.FlagZ);

            // 7. Память и MOV M: LXI H,0x0050; MVI M,0x42; MOV A,M; HLT
            var c7 = Run(0x21, 0x50, 0x00, 0x36, 0x42, 0x7E, 0x76);
            Check("MOV M: запись/чтение по HL", c7.A == 0x42 && c7.Memory[0x50] == 0x42);

            // 8. Стек PUSH/POP: LXI SP,0x0100; LXI B,0x1234; PUSH B; POP D; HLT
            var c8 = Run(0x31, 0x00, 0x01, 0x01, 0x34, 0x12, 0xC5, 0xD1, 0x76);
            Check("PUSH B / POP D: DE=0x1234", c8.DE == 0x1234);

            // 9. CALL/RET: вызываем подпрограмму, которая увеличивает A.
            // 0000: LXI SP,0x0100
            // 0003: MVI A,0x01
            // 0005: CALL 0x000C
            // 0008: HLT
            // ...
            // 000C: INR A
            // 000D: RET
            var prog9 = new byte[]
            {
                0x31, 0x00, 0x01,       // LXI SP,0x0100
                0x3E, 0x01,             // MVI A,0x01
                0xCD, 0x0C, 0x00,       // CALL 0x000C
                0x76,                   // HLT
                0x00, 0x00, 0x00,       // padding до 0x000C
                0x3C,                   // INR A
                0xC9                    // RET
            };
            var c9 = Run(prog9);
            Check("CALL/RET: A инкрементирован подпрограммой (A=2)", c9.A == 0x02);

            // 10. XCHG: LXI H,0xAAAA; LXI D,0x5555; XCHG; HLT
            var c10 = Run(0x21, 0xAA, 0xAA, 0x11, 0x55, 0x55, 0xEB, 0x76);
            Check("XCHG: HL<->DE", c10.HL == 0x5555 && c10.DE == 0xAAAA);

            // 11. Аппаратный шифт-регистр Space Invaders (порты 2/4/3)
            TestShiftRegister();

            // 12. Видеораскадровка: поворот 90° и границы буфера
            TestVideo();

            Console.WriteLine($"\nИтог: пройдено {passed}, провалено {failed}, всего {passed + failed}.");
            return failed == 0 ? 0 : 1;
        }

        static void TestShiftRegister()
        {
            var m = new InvadersMachine();
            // Программа: загрузить 0x12, затем 0x34 -> регистр = 0x3412
            // OUT 4,0x12 ; OUT 4,0x34 ; затем читаем при разных смещениях.
            // Смещение 0 -> старший байт 0x34; смещение 4 -> 0x41.
            byte[] prog =
            {
                0x3E, 0x12, 0xD3, 0x04,   // MVI A,0x12 ; OUT 4
                0x3E, 0x34, 0xD3, 0x04,   // MVI A,0x34 ; OUT 4
                0x3E, 0x00, 0xD3, 0x02,   // MVI A,0x00 ; OUT 2 (offset 0)
                0xDB, 0x03,               // IN 3 -> A
                0x76                      // HLT
            };
            Array.Copy(prog, 0, m.Cpu.Memory, 0, prog.Length);
            m.Cpu.Reset();
            for (int i = 0; i < 1000 && !m.Cpu.Halted; i++) m.Cpu.Step();
            Check("Шифт-регистр: offset 0 -> 0x34", m.Cpu.A == 0x34);

            // Повтор со смещением 4
            byte[] prog2 =
            {
                0x3E, 0x12, 0xD3, 0x04,
                0x3E, 0x34, 0xD3, 0x04,
                0x3E, 0x04, 0xD3, 0x02,   // offset 4
                0xDB, 0x03,
                0x76
            };
            var m2 = new InvadersMachine();
            Array.Copy(prog2, 0, m2.Cpu.Memory, 0, prog2.Length);
            m2.Cpu.Reset();
            for (int i = 0; i < 1000 && !m2.Cpu.Halted; i++) m2.Cpu.Step();
            Check("Шифт-регистр: offset 4 -> 0x41", m2.Cpu.A == 0x41);
        }

        static void TestVideo()
        {
            var m = new InvadersMachine();
            // Зажжём пиксель: первый байт видеопамяти, бит 0 (col=0, j=0).
            m.Cpu.Memory[0x2400] = 0x01;

            int[] buf = new int[InvadersMachine.ScreenW * InvadersMachine.ScreenH];
            bool threw = false;
            try { m.RenderFrame(buf); } catch { threw = true; }
            Check("Видео: RenderFrame без выхода за границы", !threw);

            // col=0, j=0 -> screenX=0, screenY=255 -> индекс 255*224+0
            int idx = 255 * InvadersMachine.ScreenW + 0;
            Check("Видео: поворот 90° (пиксель в нужной позиции)",
                  (buf[idx] & 0x00FFFFFF) != 0);
        }
    }
}
