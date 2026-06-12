// Хардкор-проект №64. Эмулятор Intel 8080 (Space Invaders).
// Ядро процессора: регистры, флаги (S,Z,AC,P,CY), память 64 КБ,
// полный набор опкодов, прерывания RST n.
//
// Флаговая арифметика реализована через приём carry(bit, a, b, cy),
// что обеспечивает корректный auxiliary carry (нужен для DAA/cpudiag).

using System;

namespace Emulator8080
{
    /// <summary>Процессор Intel 8080.</summary>
    public class Cpu8080
    {
        // 8-битные регистры
        public byte A, B, C, D, E, H, L;
        // 16-битные указатели
        public ushort SP, PC;

        // Флаги
        public bool FlagS;   // Sign
        public bool FlagZ;   // Zero
        public bool FlagAC;  // Auxiliary Carry (half-carry)
        public bool FlagP;   // Parity (чётность)
        public bool FlagCY;  // Carry

        public bool InterruptsEnabled; // INTE (разрешение прерываний, EI/DI)
        public bool Halted;
        public long Cycles;            // накопленные такты

        public byte[] Memory = new byte[0x10000]; // 64 КБ

        // Порты ввода-вывода (задаются машиной)
        public Func<byte, byte> InPort = _ => 0;
        public Action<byte, byte> OutPort = (_, __) => { };

        // ---- 16-битные пары регистров ----
        public ushort BC { get => (ushort)((B << 8) | C); set { B = (byte)(value >> 8); C = (byte)value; } }
        public ushort DE { get => (ushort)((D << 8) | E); set { D = (byte)(value >> 8); E = (byte)value; } }
        public ushort HL { get => (ushort)((H << 8) | L); set { H = (byte)(value >> 8); L = (byte)value; } }

        // Слово состояния процессора (A + флаги) для PUSH/POP PSW
        public ushort PSW
        {
            get
            {
                byte f = 0x02; // бит1 всегда 1
                if (FlagS)  f |= 0x80;
                if (FlagZ)  f |= 0x40;
                if (FlagAC) f |= 0x10;
                if (FlagP)  f |= 0x04;
                if (FlagCY) f |= 0x01;
                return (ushort)((A << 8) | f);
            }
            set
            {
                A = (byte)(value >> 8);
                byte f = (byte)value;
                FlagS  = (f & 0x80) != 0;
                FlagZ  = (f & 0x40) != 0;
                FlagAC = (f & 0x10) != 0;
                FlagP  = (f & 0x04) != 0;
                FlagCY = (f & 0x01) != 0;
            }
        }

        public void Reset()
        {
            A = B = C = D = E = H = L = 0;
            SP = PC = 0;
            FlagS = FlagZ = FlagAC = FlagP = FlagCY = false;
            InterruptsEnabled = false;
            Halted = false;
            Cycles = 0;
        }

        // ---- доступ к памяти ----
        public byte ReadByte(ushort addr) => Memory[addr];
        public void WriteByte(ushort addr, byte val) => Memory[addr] = val;
        private ushort ReadWord(ushort addr) => (ushort)(Memory[addr] | (Memory[(ushort)(addr + 1)] << 8));
        private void WriteWord(ushort addr, ushort val) { Memory[addr] = (byte)val; Memory[(ushort)(addr + 1)] = (byte)(val >> 8); }

        private byte NextByte() => Memory[PC++];
        private ushort NextWord() { ushort w = ReadWord(PC); PC += 2; return w; }

        // ---- стек ----
        private void Push(ushort val) { SP -= 2; WriteWord(SP, val); }
        private ushort Pop() { ushort v = ReadWord(SP); SP += 2; return v; }

        // ---- вычисление флагов ----
        private static bool Parity(byte v)
        {
            int count = 0;
            for (int i = 0; i < 8; i++) if ((v & (1 << i)) != 0) count++;
            return (count & 1) == 0; // 1 = чётное число единиц
        }

        private void SetZSP(byte v)
        {
            FlagZ = v == 0;
            FlagS = (v & 0x80) != 0;
            FlagP = Parity(v);
        }

        /// <summary>Перенос из заданного бита при сложении a+b+cy.</summary>
        private static bool Carry(int bit, byte a, byte b, bool cy)
        {
            int result = a + b + (cy ? 1 : 0);
            int carry = result ^ a ^ b;
            return (carry & (1 << bit)) != 0;
        }

        // ---- арифметика над аккумулятором ----
        private void AddA(byte val, bool cy)
        {
            byte result = (byte)(A + val + (cy ? 1 : 0));
            FlagCY = Carry(8, A, val, cy);
            FlagAC = Carry(4, A, val, cy);
            SetZSP(result);
            A = result;
        }

        private void SubA(byte val, bool cy)
        {
            // вычитание = сложение с дополнением
            AddA((byte)~val, !cy);
            FlagCY = !FlagCY;
        }

        private byte Inr(byte val)
        {
            byte result = (byte)(val + 1);
            FlagAC = (result & 0x0F) == 0;
            SetZSP(result);
            return result;
        }

        private byte Dcr(byte val)
        {
            byte result = (byte)(val - 1);
            FlagAC = !((result & 0x0F) == 0x0F);
            SetZSP(result);
            return result;
        }

        private void Dad(ushort val)
        {
            int result = HL + val;
            FlagCY = (result & 0x10000) != 0;
            HL = (ushort)result;
        }

        private void AnaA(byte val)
        {
            byte result = (byte)(A & val);
            FlagCY = false;
            FlagAC = ((A | val) & 0x08) != 0; // особенность AC у 8080 для AND
            SetZSP(result);
            A = result;
        }

        private void XraA(byte val)
        {
            A = (byte)(A ^ val);
            FlagCY = false; FlagAC = false;
            SetZSP(A);
        }

        private void OraA(byte val)
        {
            A = (byte)(A | val);
            FlagCY = false; FlagAC = false;
            SetZSP(A);
        }

        private void CmpA(byte val)
        {
            byte saved = A;
            SubA(val, false);
            A = saved; // CMP не меняет аккумулятор
        }

        private void Daa()
        {
            bool cy = FlagCY;
            byte correction = 0;
            byte lsb = (byte)(A & 0x0F);
            byte msb = (byte)(A >> 4);

            if (FlagAC || lsb > 9) correction += 0x06;
            if (FlagCY || msb > 9 || (msb >= 9 && lsb > 9))
            {
                correction += 0x60;
                cy = true;
            }
            AddA(correction, false);
            FlagCY = cy;
        }

        /// <summary>Подать прерывание RST n (n = 0..7). Вектор = n*8.</summary>
        public void Interrupt(int n)
        {
            if (!InterruptsEnabled) return;
            InterruptsEnabled = false;
            Halted = false;
            Push(PC);
            PC = (ushort)(n * 8);
            Cycles += 11;
        }

        // условные переходы/вызовы/возвраты
        private void JumpIf(bool cond) { ushort a = NextWord(); if (cond) PC = a; }
        private void CallIf(bool cond) { ushort a = NextWord(); if (cond) { Push(PC); PC = a; Cycles += 6; } }
        private void RetIf(bool cond) { if (cond) { PC = Pop(); Cycles += 6; } }

        private static readonly int[] CycleTable = BuildCycleTable();

        /// <summary>Выполнить одну инструкцию. Возвращает число потраченных тактов.</summary>
        public int Step()
        {
            if (Halted) { Cycles += 4; return 4; }

            byte op = NextByte();
            long before = Cycles;
            Cycles += CycleTable[op];

            switch (op)
            {
                case 0x00: break;                                   // NOP
                // ---- LXI ----
                case 0x01: BC = NextWord(); break;                  // LXI B
                case 0x11: DE = NextWord(); break;                  // LXI D
                case 0x21: HL = NextWord(); break;                  // LXI H
                case 0x31: SP = NextWord(); break;                  // LXI SP
                // ---- STAX / LDAX ----
                case 0x02: WriteByte(BC, A); break;                 // STAX B
                case 0x12: WriteByte(DE, A); break;                 // STAX D
                case 0x0A: A = ReadByte(BC); break;                 // LDAX B
                case 0x1A: A = ReadByte(DE); break;                 // LDAX D
                // ---- STA / LDA / SHLD / LHLD ----
                case 0x32: WriteByte(NextWord(), A); break;         // STA addr
                case 0x3A: A = ReadByte(NextWord()); break;         // LDA addr
                case 0x22: WriteWord(NextWord(), HL); break;        // SHLD addr
                case 0x2A: HL = ReadWord(NextWord()); break;        // LHLD addr
                // ---- INX / DCX ----
                case 0x03: BC++; break;
                case 0x13: DE++; break;
                case 0x23: HL++; break;
                case 0x33: SP++; break;
                case 0x0B: BC--; break;
                case 0x1B: DE--; break;
                case 0x2B: HL--; break;
                case 0x3B: SP--; break;
                // ---- INR ----
                case 0x04: B = Inr(B); break;
                case 0x0C: C = Inr(C); break;
                case 0x14: D = Inr(D); break;
                case 0x1C: E = Inr(E); break;
                case 0x24: H = Inr(H); break;
                case 0x2C: L = Inr(L); break;
                case 0x34: WriteByte(HL, Inr(ReadByte(HL))); break;
                case 0x3C: A = Inr(A); break;
                // ---- DCR ----
                case 0x05: B = Dcr(B); break;
                case 0x0D: C = Dcr(C); break;
                case 0x15: D = Dcr(D); break;
                case 0x1D: E = Dcr(E); break;
                case 0x25: H = Dcr(H); break;
                case 0x2D: L = Dcr(L); break;
                case 0x35: WriteByte(HL, Dcr(ReadByte(HL))); break;
                case 0x3D: A = Dcr(A); break;
                // ---- MVI ----
                case 0x06: B = NextByte(); break;
                case 0x0E: C = NextByte(); break;
                case 0x16: D = NextByte(); break;
                case 0x1E: E = NextByte(); break;
                case 0x26: H = NextByte(); break;
                case 0x2E: L = NextByte(); break;
                case 0x36: WriteByte(HL, NextByte()); break;
                case 0x3E: A = NextByte(); break;
                // ---- DAD ----
                case 0x09: Dad(BC); break;
                case 0x19: Dad(DE); break;
                case 0x29: Dad(HL); break;
                case 0x39: Dad(SP); break;
                // ---- вращения ----
                case 0x07: { bool b7 = (A & 0x80) != 0; A = (byte)((A << 1) | (b7 ? 1 : 0)); FlagCY = b7; break; } // RLC
                case 0x0F: { bool b0 = (A & 0x01) != 0; A = (byte)((A >> 1) | (b0 ? 0x80 : 0)); FlagCY = b0; break; } // RRC
                case 0x17: { bool b7 = (A & 0x80) != 0; A = (byte)((A << 1) | (FlagCY ? 1 : 0)); FlagCY = b7; break; } // RAL
                case 0x1F: { bool b0 = (A & 0x01) != 0; A = (byte)((A >> 1) | (FlagCY ? 0x80 : 0)); FlagCY = b0; break; } // RAR
                // ---- спец ----
                case 0x27: Daa(); break;                            // DAA
                case 0x2F: A = (byte)~A; break;                     // CMA
                case 0x37: FlagCY = true; break;                    // STC
                case 0x3F: FlagCY = !FlagCY; break;                 // CMC

                // ---- MOV (0x40..0x7F), 0x76 = HLT ----
                case 0x76: Halted = true; break;                    // HLT
                default:
                    if (op >= 0x40 && op <= 0x7F) { ExecMov(op); break; }
                    if (op >= 0x80 && op <= 0xBF) { ExecAlu(op); break; }
                    ExecRest(op);
                    break;
            }

            return (int)(Cycles - before);
        }

        // MOV dst, src
        private void ExecMov(byte op)
        {
            int dst = (op >> 3) & 7;
            int src = op & 7;
            byte val = GetReg(src);
            SetReg(dst, val);
        }

        // ADD/ADC/SUB/SBB/ANA/XRA/ORA/CMP с регистром-источником
        private void ExecAlu(byte op)
        {
            byte val = GetReg(op & 7);
            switch ((op >> 3) & 7)
            {
                case 0: AddA(val, false); break;       // ADD
                case 1: AddA(val, FlagCY); break;      // ADC
                case 2: SubA(val, false); break;       // SUB
                case 3: SubA(val, FlagCY); break;      // SBB
                case 4: AnaA(val); break;              // ANA
                case 5: XraA(val); break;              // XRA
                case 6: OraA(val); break;              // ORA
                case 7: CmpA(val); break;              // CMP
            }
        }

        // регистр по индексу: B,C,D,E,H,L,M,A
        private byte GetReg(int i) => i switch
        {
            0 => B, 1 => C, 2 => D, 3 => E, 4 => H, 5 => L, 6 => ReadByte(HL), _ => A
        };
        private void SetReg(int i, byte v)
        {
            switch (i)
            {
                case 0: B = v; break; case 1: C = v; break; case 2: D = v; break; case 3: E = v; break;
                case 4: H = v; break; case 5: L = v; break; case 6: WriteByte(HL, v); break; default: A = v; break;
            }
        }

        // остальные опкоды: переходы, вызовы, стек, IN/OUT, непосредственная арифметика
        private void ExecRest(byte op)
        {
            switch (op)
            {
                // непосредственная арифметика
                case 0xC6: AddA(NextByte(), false); break;   // ADI
                case 0xCE: AddA(NextByte(), FlagCY); break;  // ACI
                case 0xD6: SubA(NextByte(), false); break;   // SUI
                case 0xDE: SubA(NextByte(), FlagCY); break;  // SBI
                case 0xE6: AnaA(NextByte()); break;          // ANI
                case 0xEE: XraA(NextByte()); break;          // XRI
                case 0xF6: OraA(NextByte()); break;          // ORI
                case 0xFE: CmpA(NextByte()); break;          // CPI

                // JMP / условные
                case 0xC3: case 0xCB: PC = NextWord(); break;       // JMP (0xCB — недокум. дубль)
                case 0xC2: JumpIf(!FlagZ); break;  // JNZ
                case 0xCA: JumpIf(FlagZ); break;   // JZ
                case 0xD2: JumpIf(!FlagCY); break; // JNC
                case 0xDA: JumpIf(FlagCY); break;  // JC
                case 0xE2: JumpIf(!FlagP); break;  // JPO
                case 0xEA: JumpIf(FlagP); break;   // JPE
                case 0xF2: JumpIf(!FlagS); break;  // JP
                case 0xFA: JumpIf(FlagS); break;   // JM

                // CALL / условные
                case 0xCD: case 0xDD: case 0xED: case 0xFD: { ushort a = NextWord(); Push(PC); PC = a; break; } // CALL (+ недокум.)
                case 0xC4: CallIf(!FlagZ); break;  // CNZ
                case 0xCC: CallIf(FlagZ); break;   // CZ
                case 0xD4: CallIf(!FlagCY); break; // CNC
                case 0xDC: CallIf(FlagCY); break;  // CC
                case 0xE4: CallIf(!FlagP); break;  // CPO
                case 0xEC: CallIf(FlagP); break;   // CPE
                case 0xF4: CallIf(!FlagS); break;  // CP
                case 0xFC: CallIf(FlagS); break;   // CM

                // RET / условные
                case 0xC9: case 0xD9: PC = Pop(); break;            // RET (0xD9 — недокум. дубль)
                case 0xC0: RetIf(!FlagZ); break;   // RNZ
                case 0xC8: RetIf(FlagZ); break;    // RZ
                case 0xD0: RetIf(!FlagCY); break;  // RNC
                case 0xD8: RetIf(FlagCY); break;   // RC
                case 0xE0: RetIf(!FlagP); break;   // RPO
                case 0xE8: RetIf(FlagP); break;    // RPE
                case 0xF0: RetIf(!FlagS); break;   // RP
                case 0xF8: RetIf(FlagS); break;    // RM

                // RST n
                case 0xC7: Push(PC); PC = 0x00; break;
                case 0xCF: Push(PC); PC = 0x08; break;
                case 0xD7: Push(PC); PC = 0x10; break;
                case 0xDF: Push(PC); PC = 0x18; break;
                case 0xE7: Push(PC); PC = 0x20; break;
                case 0xEF: Push(PC); PC = 0x28; break;
                case 0xF7: Push(PC); PC = 0x30; break;
                case 0xFF: Push(PC); PC = 0x38; break;

                // PUSH / POP
                case 0xC5: Push(BC); break;
                case 0xD5: Push(DE); break;
                case 0xE5: Push(HL); break;
                case 0xF5: Push(PSW); break;
                case 0xC1: BC = Pop(); break;
                case 0xD1: DE = Pop(); break;
                case 0xE1: HL = Pop(); break;
                case 0xF1: PSW = Pop(); break;

                // обмены и стек-операции
                case 0xEB: { ushort t = DE; DE = HL; HL = t; break; }                 // XCHG
                case 0xE3: { ushort t = ReadWord(SP); WriteWord(SP, HL); HL = t; break; } // XTHL
                case 0xF9: SP = HL; break;                                            // SPHL
                case 0xE9: PC = HL; break;                                            // PCHL

                // ввод-вывод и управление прерываниями
                case 0xDB: A = InPort(NextByte()); break;          // IN port
                case 0xD3: OutPort(NextByte(), A); break;          // OUT port
                case 0xFB: InterruptsEnabled = true; break;        // EI
                case 0xF3: InterruptsEnabled = false; break;       // DI

                // недокументированные NOP
                case 0x08: case 0x10: case 0x18: case 0x20: case 0x28: case 0x30: case 0x38:
                    break;

                default:
                    throw new NotImplementedException($"Опкод 0x{op:X2} не реализован (PC=0x{(PC - 1):X4})");
            }
        }

        // Таблица тактов выполнения опкодов (базовая, без учёта условных переходов).
        private static int[] BuildCycleTable()
        {
            // Стандартная таблица тактов 8080 (256 значений).
            return new int[]
            {
              4,10, 7, 5, 5, 5, 7, 4, 4,10, 7, 5, 5, 5, 7, 4, // 00
              4,10, 7, 5, 5, 5, 7, 4, 4,10, 7, 5, 5, 5, 7, 4, // 10
              4,10,16, 5, 5, 5, 7, 4, 4,10,16, 5, 5, 5, 7, 4, // 20
              4,10,13, 5,10,10,10, 4, 4,10,13, 5, 5, 5, 7, 4, // 30
              5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5, // 40
              5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5, // 50
              5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5, // 60
              7, 7, 7, 7, 7, 7, 7, 7, 5, 5, 5, 5, 5, 5, 7, 5, // 70
              4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4, // 80
              4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4, // 90
              4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4, // A0
              4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4, // B0
              5,10,10,10,11,11, 7,11, 5,10,10,10,11,17, 7,11, // C0
              5,10,10,10,11,11, 7,11, 5,10,10,10,11,17, 7,11, // D0
              5,10,10,18,11,11, 7,11, 5, 5,10, 5,11,17, 7,11, // E0
              5,10,10, 4,11,11, 7,11, 5, 5,10, 4,11,17, 7,11, // F0
            };
        }
    }
}
