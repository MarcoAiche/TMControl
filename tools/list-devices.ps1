# Lists every connected Thrustmaster HID device (vendor 044F): product ID, name, firmware version,
# report sizes and feature report IDs, plus the wheel's driver settings key. Read-only.
#   powershell -ExecutionPolicy Bypass -File tools\list-devices.ps1
$code = @'
using System; using System.Text; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles; using System.Collections.Generic;
public static class TmList {
  [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
  [DllImport("setupapi.dll")] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
  [StructLayout(LayoutKind.Sequential)] struct SP_DID { public int cbSize; public Guid g; public int flags; public IntPtr r; }
  [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DID did);
  [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DID did, IntPtr buf, int size, out int req, IntPtr dev);
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [StructLayout(LayoutKind.Sequential)] struct ATTR { public int Size; public ushort Vid, Pid, Ver; }
  [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref ATTR a);
  [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] b, int len);
  [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
  [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
  [StructLayout(LayoutKind.Sequential)] struct CAPS { public ushort Usage, UsagePage, InLen, OutLen, FeatLen; [MarshalAs(UnmanagedType.ByValArray, SizeConst=17)] public ushort[] r; public ushort nLink, nInBtn, nInVal, nInData, nOutBtn, nOutVal, nOutData, nFeatBtn, nFeatVal, nFeatData; }
  [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out CAPS c);
  [StructLayout(LayoutKind.Explicit, Size=72)] struct VCAPS { [FieldOffset(2)] public byte ReportID; }
  [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, [Out] VCAPS[] c, ref ushort len, IntPtr p);
  public static string Run(){
    var sb=new StringBuilder(); Guid g; HidD_GetHidGuid(out g); IntPtr set=SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
    for(int i=0;;i++){ var did=new SP_DID(); did.cbSize=Marshal.SizeOf(did); if(!SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref g,i,ref did)) break;
      int req; SetupDiGetDeviceInterfaceDetail(set,ref did,IntPtr.Zero,0,out req,IntPtr.Zero); IntPtr buf=Marshal.AllocHGlobal(req); Marshal.WriteInt32(buf,IntPtr.Size==8?8:6);
      SetupDiGetDeviceInterfaceDetail(set,ref did,buf,req,out req,IntPtr.Zero); string path=Marshal.PtrToStringUni(new IntPtr(buf.ToInt64()+4)); Marshal.FreeHGlobal(buf);
      if(path.IndexOf("vid_044f",StringComparison.OrdinalIgnoreCase)<0) continue;
      using(var h=CreateFile(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
        if(h.IsInvalid) continue;
        var a=new ATTR(); a.Size=Marshal.SizeOf(a); HidD_GetAttributes(h,ref a);
        var nb=new byte[256]; string name=HidD_GetProductString(h,nb,nb.Length)?Encoding.Unicode.GetString(nb).TrimEnd('\0'):"?";
        sb.AppendLine(string.Format("PID {0:X4}  firmware {1}.{2:00}  product string \"{3}\"", a.Pid, a.Ver>>8, a.Ver&0xFF, name));
        sb.AppendLine("  path: "+path);
        IntPtr pp; if(HidD_GetPreparsedData(h,out pp)){ CAPS c; HidP_GetCaps(pp,out c);
          var ids=new SortedSet<byte>(); ushort n=c.nFeatVal; if(n>0){ var vc=new VCAPS[n]; HidP_GetValueCaps(2,vc,ref n,pp); foreach(var v in vc) ids.Add(v.ReportID); }
          sb.AppendLine(string.Format("  usage page 0x{0:X} usage 0x{1:X}  input {2} bytes, output {3} bytes, feature {4} bytes  feature IDs: {5}", c.UsagePage, c.Usage, c.InLen, c.OutLen, c.FeatLen, string.Join(",", new List<byte>(ids).ConvertAll(x=>"0x"+x.ToString("X2")).ToArray())));
          HidD_FreePreparsedData(pp); }
      }
    }
    return sb.Length>0?sb.ToString():"No Thrustmaster HID device found.";
  }
}
'@
Add-Type -TypeDefinition $code
[TmList]::Run()
"--- driver settings keys (tmhidusb\Parameters)"
Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\tmhidusb\Parameters' -ErrorAction SilentlyContinue | ForEach-Object { $vals = (($_ | Get-ItemProperty).PSObject.Properties | Where-Object { $_.Name -notmatch '^PS' } | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', '; "  " + $_.PSChildName + "  (" + $vals + ")" }
"--- USB device instances"
Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match 'VID_044F' } | ForEach-Object { "  {0}  {1}" -f $_.InstanceId, $_.FriendlyName }
