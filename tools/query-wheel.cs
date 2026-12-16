// query-wheel: asks Thrustmaster's DirectInput driver (tmpid.dll) for the read-only IDs of the
// connected wheel, the same way TM Control detects the rim. Only the GET commands below are sent.
// Build: tools\build-tools.cmd    Run: tools\query-wheel.exe
// Typical output on a T300 RS with the TM Open Wheel:  DEFAULT_RIM_CODE = 9, WHEEL_ID = 3
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class QueryWheel
{
    [DllImport("dinput8.dll")] static extern int DirectInput8Create(IntPtr h, int v, ref Guid riid, out IntPtr di, IntPtr o);
    delegate int CreateDeviceD(IntPtr s, ref Guid g, out IntPtr d, IntPtr o);
    delegate int EnumDevicesD(IntPtr s, int t, EnumCb cb, IntPtr r, int f);
    delegate int EnumCb(IntPtr item, IntPtr r);
    delegate int VoidD(IntPtr s);
    delegate int PtrD(IntPtr s, IntPtr p);
    delegate int CoopD(IntPtr s, IntPtr h, int f);
    static T Fn<T>(IntPtr o, int slot) where T : class
    { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size), typeof(T)); }

    // GET escape commands found in tmpid.dll's dispatcher (each returns 4 bytes)
    static readonly int[] Codes = { 0x1003, 0x1016, 0x1017, 0x1018, 0x101E, 0x100A, 0x100C, 0x1010, 0x1019 };
    static readonly string[] Names = { "DEFAULT_RIM_CODE", "WHEEL_ID", "EXTENDED_WHEEL_ID", "WHEEL_MODE", "WHEEL_ID_GROUP", "BASE_CODE", "PRODUCT_CODE", "SERIAL_NUMBER", "RIM_FW_VERSION" };

    [STAThread]
    static int Main()
    {
        var iid = new Guid("BF798031-483A-4DA2-AA99-5D64ED369700");
        IntPtr di;
        if (DirectInput8Create(Marshal.GetHINSTANCE(typeof(QueryWheel).Module), 0x800, ref iid, out di, IntPtr.Zero) != 0) { Console.WriteLine("DirectInput not available"); return 1; }
        Guid inst = Guid.Empty; string product = "";
        EnumCb cb = (item, r) =>
        {
            var prod = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 20), typeof(Guid));
            uint d1 = BitConverter.ToUInt32(prod.ToByteArray(), 0);
            if ((d1 & 0xFFFF) != 0x044F) return 1;              // Thrustmaster vendor ID
            inst = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 4), typeof(Guid));
            product = string.Format("VID 044F PID {0:X4}", d1 >> 16);
            return 0;
        };
        Fn<EnumDevicesD>(di, 4)(di, 4, cb, IntPtr.Zero, 0x1 | 0x100);   // game controllers, attached, force feedback
        if (inst == Guid.Empty) { Console.WriteLine("No Thrustmaster force-feedback wheel found."); return 1; }
        Console.WriteLine("Wheel: " + product);

        IntPtr dev; Fn<CreateDeviceD>(di, 3)(di, ref inst, out dev, IntPtr.Zero);
        IntPtr fmt = Marshal.AllocHGlobal(32);
        Marshal.WriteInt32(fmt, 0, 32); Marshal.WriteInt32(fmt, 4, 24); Marshal.WriteInt32(fmt, 8, 1);
        Marshal.WriteInt32(fmt, 12, 80); Marshal.WriteInt32(fmt, 16, 0); Marshal.WriteIntPtr(fmt, 24, IntPtr.Zero);
        Fn<PtrD>(dev, 11)(dev, fmt);
        using (var form = new Form())
        {
            Fn<CoopD>(dev, 13)(dev, form.Handle, 0x1 | 0x8);     // EXCLUSIVE | BACKGROUND, needed for Escape
            int hr = Fn<VoidD>(dev, 7)(dev);
            if (hr != 0) { Console.WriteLine("Could not acquire the wheel (0x" + hr.ToString("X8") + "). Close games / Thrustmaster's panel and retry."); return 1; }
            IntPtr esc = Marshal.AllocHGlobal(40), outBuf = Marshal.AllocHGlobal(4);
            for (int i = 0; i < Codes.Length; i++)
            {
                for (int k = 0; k < 40; k += 4) Marshal.WriteInt32(esc, k, 0);
                Marshal.WriteInt32(esc, 0, 40); Marshal.WriteInt32(esc, 4, Codes[i]);      // DIEFFESCAPE (x64 layout)
                Marshal.WriteIntPtr(esc, 24, outBuf); Marshal.WriteInt32(esc, 32, 4);
                Marshal.WriteInt32(outBuf, 0);
                int r = Fn<PtrD>(dev, 24)(dev, esc);
                uint v = (uint)Marshal.ReadInt32(outBuf);
                Console.WriteLine(r == 0 ? string.Format("0x{0:X4} {1,-18} = {2} (0x{2:X})", Codes[i], Names[i], v)
                                         : string.Format("0x{0:X4} {1,-18}   failed 0x{2:X8}", Codes[i], Names[i], r));
            }
            Fn<VoidD>(dev, 8)(dev);
        }
        Fn<VoidD>(dev, 2)(dev); Fn<VoidD>(di, 2)(di);
        return 0;
    }
}
