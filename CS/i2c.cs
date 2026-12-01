using System;
using System.Collections.Generic;
using System.Device.I2c;
using System.Threading;

const int I2cBusId = 1;
int[] targetAddresses = { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25 };

// Адреса регистров MCP23017 (режим BANK = 0)
const byte IODIRA = 0x00; // Направление портов A и B (0xFF = все пины на вход)
const byte GPIOA  = 0x12; // Входы порта A (каналы 1..8), следом идёт GPIOB (0x13, каналы 9..16)

var boards = new Dictionary<int, I2cDevice>();

// Готовые 16-битные слова состояния для каждой платы (0x20..0x25)
ushort[] modbusRegisters = new ushort[targetAddresses.Length];

// Функция инициализации портов MCP23017 на вход
static void InitBoard(I2cDevice device)
{
    device.Write(new byte[] { IODIRA, 0xFF, 0xFF });
}

// Первичное сканирование диапазона 0x20..0x25
foreach (int addr in targetAddresses)
{
    try
    {
        var device = I2cDevice.Create(new I2cConnectionSettings(I2cBusId, addr));
        InitBoard(device);
        boards[addr] = device;
        Console.WriteLine($"[OK] Плата 0x{addr:X2} подключена.");
    }
    catch
    {
        Console.WriteLine($"[--] Плата 0x{addr:X2} отсутствует.");
    }
}

if (boards.Count == 0)
{
    Console.WriteLine("Активные платы не найдены. Проверьте питание и шину I2C.");
    return;
}

byte[] regPointer = new byte[] { GPIOA };
byte[] readBuf = new byte[2];

Console.WriteLine("\nОпрос запущен (Ctrl+C — остановка)...\n");

while (true)
{
    for (int idx = 0; idx < targetAddresses.Length; idx++)
    {
        int addr = targetAddresses[idx];
        if (!boards.TryGetValue(addr, out var device))
            continue;

        try
        {
            // Читаем сразу 2 байта: GPIOA (каналы 1..8) и GPIOB (каналы 9..16)
            device.WriteRead(regPointer, readBuf);

            // Собираем 16-битное слово (прямая логика: 1 = замкнут, 0 = разомкнут)
            ushort stateMask = (ushort)(readBuf[0] | (readBuf[1] << 8));
            modbusRegisters[idx] = stateMask;

            string bits = Convert.ToString(stateMask, 2).PadLeft(16, '0');
            Console.WriteLine($"0x{addr:X2} [Reg {idx}]: 0x{stateMask:X4} | Биты (16..1): {bits}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"0x{addr:X2} [Reg {idx}]: сбой чтения ({ex.Message}), повторная инициализация...");
            try { InitBoard(device); } catch { }
        }
    }

    Console.WriteLine(new string('-', 58));
    Thread.Sleep(200);
}
