# Records which button number each physical button sends, so you can map a rim's photo.
# Read-only. Run it, then press the buttons one at a time in a known order:
#   powershell -ExecutionPolicy Bypass -File tools\record-buttons.ps1 -Seconds 300
# Optional: -ProductId B66E (product ID of the base, see tools\list-devices.ps1).
# Output lines look like "12:01:03.4  button 10" (1-based, same numbers as the Buttons page) and "hat 2" (0 = up, clockwise, 8 directions).
# Report layout (T300 RS, input report 0x07): bytes 1-8 axes, bytes 11-13 buttons (bit 0 of byte 11 = button 1), byte 14 hat.
# Other bases may use a different layout: check the raw bytes printed with -Raw.
param([int]$Seconds = 300, [string]$ProductId = 'B66E', [switch]$Raw)
$code = @'
using System; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class TmRec {
  [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
  [DllImport("setupapi.dll")] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
  [StructLayout(LayoutKind.Sequential)] struct SP_DID { public int cbSize; public Guid g; public int flags; public IntPtr r; }
  [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DID did);
  [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DID did, IntPtr buf, int size, out int req, IntPtr dev);
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError=true)] static extern bool ReadFile(SafeFileHandle h, byte[] b, int n, out int r, IntPtr o);
  static string Path(string pid){ Guid g; HidD_GetHidGuid(out g); IntPtr set=SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
    for(int i=0;;i++){ var did=new SP_DID(); did.cbSize=Marshal.SizeOf(did); if(!SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref g,i,ref did)) return null;
      int req; SetupDiGetDeviceInterfaceDetail(set,ref did,IntPtr.Zero,0,out req,IntPtr.Zero); IntPtr buf=Marshal.AllocHGlobal(req); Marshal.WriteInt32(buf,8);
      SetupDiGetDeviceInterfaceDetail(set,ref did,buf,req,out req,IntPtr.Zero); string p=Marshal.PtrToStringUni(new IntPtr(buf.ToInt64()+4)); Marshal.FreeHGlobal(buf);
      if(p.IndexOf("vid_044f&pid_"+pid,StringComparison.OrdinalIgnoreCase)>=0) return p; } }
  public static void Run(int seconds, string pid, bool raw){
    string p=Path(pid); if(p==null){ Console.WriteLine("Device 044F:"+pid+" not found."); return; }
    using(var h=CreateFile(p,0xC0000000,3,IntPtr.Zero,3,0,IntPtr.Zero)){
      var end=DateTime.Now.AddSeconds(seconds); uint prev=0; byte prevHat=0x0F; var b=new byte[64]; int r;
      Console.WriteLine("Recording for "+seconds+" s. Press buttons one at a time.");
      while(DateTime.Now<end && ReadFile(h,b,64,out r,IntPtr.Zero)){
        if(b[0]!=7) continue;
        uint bits=(uint)(b[11] | (b[12]<<8) | (b[13]<<16)); uint down=bits & ~prev; string t=DateTime.Now.ToString("HH:mm:ss.f");
        for(int i=0;i<24;i++) if((down & (1u<<i))!=0) Console.WriteLine(t+"  button "+(i+1)+(raw?"   raw "+BitConverter.ToString(b,0,16):""));
        if(b[14]!=prevHat && b[14]!=0x0F) Console.WriteLine(t+"  hat "+b[14]);
        prev=bits; prevHat=b[14];
      }
    }
  }
}
'@
Add-Type -TypeDefinition $code
[TmRec]::Run($Seconds, $ProductId, [bool]$Raw)
