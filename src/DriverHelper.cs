using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SellingPoint {
public sealed class Device {
 public string Id, Name, Class, Version, Inf, Provider;
 public string[] HardwareIds; public string[] CompatibleIds=new string[0];
 public int Problem;
 /// <summary>Installed driver as Windows recorded it (DEVPKEY_Device_DriverRank / DriverDate / MatchingDeviceId); -1 / MinValue / null when unknown.</summary>
 public int InstalledRank=-1; public DateTime InstalledDate=DateTime.MinValue; public string MatchingId;
 /// <summary>The installed driver's own INF name ("rt25cx21x64.inf") behind Windows' published name ("oem12.inf"); null when not known.</summary>
 public string OriginalInf;
 public string Status { get { return Problem == 28 ? "미설치 (코드 28)" : Problem == 0 ? "정상" : Problem == 22 ? "사용 안 함 (코드 22)" : Problem == 43 ? "장치 오류 (코드 43)" : "문제 코드 " + Problem; } }
}
public sealed class Candidate {
 public Device Device; public string Path, Name, Provider, Version, Date;
 public string Fingerprint;
 /// <summary>Rank Windows computed for this INF on this device (SP_DRVINSTALL_PARAMS.Rank, 0xSSGGTHHH); lower is better.</summary>
 public int Rank=Int32.MaxValue;
}
public static class Native {
 [StructLayout(LayoutKind.Sequential)] public struct DevInfo { public uint Size; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
 [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct InstallParams {
  public uint Size, Flags, FlagsEx; public IntPtr Parent, Callback, Context, Queue, ReservedPtr; public uint Reserved;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string DriverPath;
 }
 [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct DriverInfo {
  public uint Size, Type; public IntPtr Reserved;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Description;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Manufacturer;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Provider;
  public System.Runtime.InteropServices.ComTypes.FILETIME Date; public ulong Version;
 }
 [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct DriverDetail {
  public uint Size; public System.Runtime.InteropServices.ComTypes.FILETIME Date;
  public uint CompatOffset, CompatLength; public IntPtr Reserved;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Section;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string InfFile;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Description;
  public char HardwareId;
 }
 [DllImport("setupapi.dll", SetLastError=true)] static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr guid, IntPtr parent);
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiOpenDeviceInfo(IntPtr set, string id, IntPtr parent, uint flags, ref DevInfo dev);
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiGetDeviceInstallParams(IntPtr set, ref DevInfo dev, ref InstallParams p);
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiSetDeviceInstallParams(IntPtr set, ref DevInfo dev, ref InstallParams p);
 [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref DevInfo dev, uint type);
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiEnumDriverInfo(IntPtr set, ref DevInfo dev, uint type, uint index, ref DriverInfo info);
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiGetDriverInfoDetail(IntPtr set, ref DevInfo dev, ref DriverInfo driver, IntPtr detail, uint size, out uint required);
 [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDriverInfoList(IntPtr set, ref DevInfo dev, uint type);
 [StructLayout(LayoutKind.Sequential)] public struct DrvInstallParams { public uint Size, Rank, Flags; public IntPtr PrivateData; public uint Reserved; }
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiGetDriverInstallParams(IntPtr set, ref DevInfo dev, ref DriverInfo driver, ref DrvInstallParams p);
 // Installed-driver properties (devpkey.h, DEVPKEY_Device_Driver* = {a8b865dd-2e3d-4094-ad97-e593a70c75d6}: 2 date, 8 matching ID, 14 rank)
 [StructLayout(LayoutKind.Sequential)] struct DevPropKey { public Guid Fmtid; public uint Pid; }
 [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
 [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DevPropKey key, out uint type, byte[] buffer, ref uint size, uint flags);
 static readonly Guid DriverProps=new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6");
 static byte[] DeviceProperty(uint devInst,uint pid){var key=new DevPropKey{Fmtid=DriverProps,Pid=pid};uint type,size=0;CM_Get_DevNode_PropertyW(devInst,ref key,out type,null,ref size,0);if(size==0||size>4096)return null;var buffer=new byte[size];return CM_Get_DevNode_PropertyW(devInst,ref key,out type,buffer,ref size,0)==0?buffer:null;}
 [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupGetInfDriverStoreLocationW(string fileName, IntPtr alternatePlatform, string localeName, StringBuilder returnBuffer, int returnBufferSize, out int requiredSize);
 /// <summary>The driver's own INF name for a published one (oem12.inf → rt25cx21x64.inf, from its Driver Store folder); an in-box INF is its own name; null when unknown.</summary>
 public static string OriginalInf(string inf){
  string name=Path.GetFileName((inf??"").Trim());if(name.Length==0)return null;
  if(!name.StartsWith("oem",StringComparison.OrdinalIgnoreCase))return name;
  try{var buffer=new StringBuilder(1024);int needed;if(SetupGetInfDriverStoreLocationW(name,IntPtr.Zero,null,buffer,buffer.Capacity,out needed))return Path.GetFileName(buffer.ToString());}catch(Exception){}
  return null;
 }
 static string DeviceText(uint devInst,uint pid){var b=DeviceProperty(devInst,pid);if(b==null||b.Length<2)return null;string s=Encoding.Unicode.GetString(b);int end=s.IndexOf('\0');if(end>=0)s=s.Substring(0,end);s=s.Trim();return s.Length>0?s:null;}
 /// <summary>Fill rank/date/matching ID of the installed driver; leaves the "unknown" defaults when Windows has none (no driver) or the call fails.
 /// Version, INF and provider are also taken from the device itself (3 version, 5 INF, 9 provider) when Windows has them: the WMI list they come
 /// from otherwise (Win32_PnPSignedDriver) is not refreshed right after an install — on a real PC it still showed the old or an empty version
 /// minutes later, so every finished install was reported as "not confirmed".</summary>
 public static void ReadInstalled(Device d){
  try{uint inst;if(CM_Locate_DevNodeW(out inst,d.Id,0)!=0)return;
   string version=DeviceText(inst,3);if(version!=null){d.Version=version;string inf=DeviceText(inst,5);if(inf!=null)d.Inf=inf;string provider=DeviceText(inst,9);if(provider!=null)d.Provider=provider;}
   var rank=DeviceProperty(inst,14);if(rank!=null&&rank.Length>=4)d.InstalledRank=BitConverter.ToInt32(rank,0);
   var date=DeviceProperty(inst,2);if(date!=null&&date.Length>=8){long ft=BitConverter.ToInt64(date,0);if(ft>0)d.InstalledDate=DateTime.FromFileTimeUtc(ft).Date;}
   var match=DeviceProperty(inst,8);if(match!=null&&match.Length>=2)d.MatchingId=Encoding.Unicode.GetString(match).TrimEnd('\0');
  }catch(Exception){/* properties are an optimisation; classification falls back to version comparison */}
 }
 [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
 static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
 public static string VersionText(ulong v) { return String.Format("{0}.{1}.{2}.{3}", v >> 48, (v >> 32) & 65535, (v >> 16) & 65535, v & 65535); }
 public static string Hash(string path) { using(var s=File.OpenRead(path)) using(var h=System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)); }
 [DllImport("newdev.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] static extern bool DiInstallDevice(IntPtr parent,IntPtr set,ref DevInfo device,ref DriverInfo driver,uint flags,[MarshalAs(UnmanagedType.Bool)] out bool reboot);
 /// <param name="quiet">Unattended run: DIIDFLAG_NOFINISHINSTALLUI, so a driver's finish-install pages cannot block the run (Windows runs them later).</param>
 public static bool InstallSelected(Candidate candidate,bool quiet=false){
  if(!File.Exists(candidate.Path)||Hash(candidate.Path)!=candidate.Fingerprint)throw new InvalidDataException("검증 후 INF 변경");
  IntPtr set=SetupDiCreateDeviceInfoList(IntPtr.Zero,IntPtr.Zero);if(set==new IntPtr(-1))throw new Win32Exception(Marshal.GetLastWin32Error());
  try{var dev=new DevInfo{Size=(uint)Marshal.SizeOf(typeof(DevInfo))};Check(SetupDiOpenDeviceInfo(set,candidate.Device.Id,IntPtr.Zero,0,ref dev));var parameters=new InstallParams{Size=(uint)Marshal.SizeOf(typeof(InstallParams))};Check(SetupDiGetDeviceInstallParams(set,ref dev,ref parameters));parameters.DriverPath=candidate.Path;parameters.Flags|=0x10000;parameters.FlagsEx|=0x800;Check(SetupDiSetDeviceInstallParams(set,ref dev,ref parameters));
   try{Check(SetupDiBuildDriverInfoList(set,ref dev,2));for(uint i=0;;i++){
    var info=new DriverInfo{Size=(uint)Marshal.SizeOf(typeof(DriverInfo))};if(!SetupDiEnumDriverInfo(set,ref dev,2,i,ref info)){int error=Marshal.GetLastWin32Error();if(error==259)break;throw new Win32Exception(error);}
    uint needed;SetupDiGetDriverInfoDetail(set,ref dev,ref info,IntPtr.Zero,0,out needed);uint bytes=Math.Max(needed,(uint)Marshal.SizeOf(typeof(DriverDetail)));IntPtr buffer=Marshal.AllocHGlobal((int)bytes);
    try{Marshal.WriteInt32(buffer,Marshal.SizeOf(typeof(DriverDetail)));Check(SetupDiGetDriverInfoDetail(set,ref dev,ref info,buffer,bytes,out needed));var detail=(DriverDetail)Marshal.PtrToStructure(buffer,typeof(DriverDetail));if(!Path.GetFullPath(detail.InfFile).Equals(Path.GetFullPath(candidate.Path),StringComparison.OrdinalIgnoreCase)||VersionText(info.Version)!=candidate.Version)continue;
     if(Hash(candidate.Path)!=candidate.Fingerprint)throw new InvalidDataException("설치 직전 INF 변경");bool reboot;
     // DIIDFLAG_INSTALLCOPYINFDRIVERS (0x8): also install the INFs the driver names with CopyINF (DCH component/extension INFs), as Windows Update does.
     uint flags=quiet?0x2u:0u;
     if(!DiInstallDevice(IntPtr.Zero,set,ref dev,ref info,flags|0x8,out reboot)){int error=Marshal.GetLastWin32Error();if(error!=1004)throw new Win32Exception(error);Check(DiInstallDevice(IntPtr.Zero,set,ref dev,ref info,flags,out reboot));}
     return reboot;
    }finally{Marshal.FreeHGlobal(buffer);}
   }throw new InvalidDataException("선택 장치에서 해당 INF/버전을 다시 찾지 못했습니다.");}finally{SetupDiDestroyDriverInfoList(set,ref dev,2);}
  }finally{SetupDiDestroyDeviceInfoList(set);}
 }

 public static List<Candidate> Match(Device device, string[] directories, CancellationToken token, Action<string> log) {
  var result = new List<Candidate>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
  if(set == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
  try {
   var dev = new DevInfo(); dev.Size=(uint)Marshal.SizeOf(typeof(DevInfo));
   Check(SetupDiOpenDeviceInfo(set, device.Id, IntPtr.Zero, 0, ref dev));
   foreach(string dir in directories) {
    token.ThrowIfCancellationRequested();
    var p=new InstallParams(); p.Size=(uint)Marshal.SizeOf(typeof(InstallParams));
    Check(SetupDiGetDeviceInstallParams(set, ref dev, ref p));
    p.DriverPath=dir; p.FlagsEx |= 0x800; // DI_FLAGSEX_ALLOWEXCLUDEDDRVS (PnP packages)
    Check(SetupDiSetDeviceInstallParams(set, ref dev, ref p));
    try {
     if(!SetupDiBuildDriverInfoList(set, ref dev, 2)) { log("호환 목록 생성 실패: "+device.Name+" / "+dir+" / "+Marshal.GetLastWin32Error()); continue; }
     for(uint i=0;;i++) {
      token.ThrowIfCancellationRequested();
      var info=new DriverInfo(); info.Size=(uint)Marshal.SizeOf(typeof(DriverInfo));
      if(!SetupDiEnumDriverInfo(set,ref dev,2,i,ref info)) {
       int err=Marshal.GetLastWin32Error(); if(err!=259) throw new Win32Exception(err); break;
      }
      uint needed; SetupDiGetDriverInfoDetail(set,ref dev,ref info,IntPtr.Zero,0,out needed);
      uint bytes=Math.Max(needed,(uint)Marshal.SizeOf(typeof(DriverDetail)));
      IntPtr buffer=Marshal.AllocHGlobal((int)bytes);
      try {
       Marshal.WriteInt32(buffer,Marshal.SizeOf(typeof(DriverDetail)));
       Check(SetupDiGetDriverInfoDetail(set,ref dev,ref info,buffer,bytes,out needed));
       var detail=(DriverDetail)Marshal.PtrToStructure(buffer,typeof(DriverDetail));
       string path=System.IO.Path.GetFullPath(detail.InfFile);
       // Only offer packages inside the directory explicitly selected for this search.
       if(!String.Equals(System.IO.Path.GetDirectoryName(path),dir,StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || !seen.Add(path)) continue;
       long ft=((long)info.Date.dwHighDateTime << 32) | (uint)info.Date.dwLowDateTime;
       var rankParams=new DrvInstallParams{Size=(uint)Marshal.SizeOf(typeof(DrvInstallParams))};int windowsRank=SetupDiGetDriverInstallParams(set,ref dev,ref info,ref rankParams)?unchecked((int)rankParams.Rank):Int32.MaxValue;
       result.Add(new Candidate {Device=device,Path=path,Name=info.Description,Provider=info.Provider,Version=VersionText(info.Version),Date=ft>0?DateTime.FromFileTimeUtc(ft).ToString("yyyy-MM-dd"):"",Fingerprint=Hash(path),Rank=windowsRank});
      } finally { Marshal.FreeHGlobal(buffer); }
     }
    } finally { SetupDiDestroyDriverInfoList(set,ref dev,2); }
   }
  } finally { SetupDiDestroyDeviceInfoList(set); }
  return result;
 }
}
public static class Backend {
 static string Value(ManagementBaseObject o,string key) { return Convert.ToString(o[key]); }
 internal static Func<List<Device>> InventoryReader=ReadDevices; public static List<Device> Scan(){return InventoryReader();}
 public static List<Device> ReadDevices() {
  var installed=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
  using(var q=new ManagementObjectSearcher("SELECT DeviceID, DriverVersion, InfName, DriverProviderName FROM Win32_PnPSignedDriver"))
  using(var rows=q.Get()) foreach(ManagementObject r in rows) using(r) {
   string id=Value(r,"DeviceID"); if(id.Length>0) installed[id]=new[]{Value(r,"DriverVersion"),Value(r,"InfName"),Value(r,"DriverProviderName")};
  }
  var devices=new List<Device>();
  using(var q=new ManagementObjectSearcher("SELECT PNPDeviceID, Name, PNPClass, HardwareID, CompatibleID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present=True"))
  using(var rows=q.Get()) foreach(ManagementObject r in rows) using(r) {
   string id=Value(r,"PNPDeviceID"); if(id.Length==0) continue;
   string[] current; if(!installed.TryGetValue(id,out current)) current=new[]{"","",""};
   var device=new Device {Id=id,Name=Value(r,"Name"),Class=Value(r,"PNPClass"),HardwareIds=r["HardwareID"] as string[] ?? new string[0],CompatibleIds=r["CompatibleID"] as string[] ?? new string[0],Problem=Convert.ToInt32(r["ConfigManagerErrorCode"]),Version=current[0],Inf=current[1],Provider=current[2]};
   if(device.Problem!=28){Native.ReadInstalled(device);if(!String.IsNullOrEmpty(device.Inf))device.OriginalInf=Native.OriginalInf(device.Inf);}devices.Add(device);
  }
  return devices.OrderByDescending(d=>d.Problem!=0).ThenBy(d=>d.Name).ToList();
 }
 public static string[] Directories(string root, CancellationToken token, Action<string> log) {return Backend2.Directories(root,token,log);}
 public static Version OsVersion(){using(var q=new ManagementObjectSearcher("SELECT Version, ProductType FROM Win32_OperatingSystem"))using(var rows=q.Get())foreach(ManagementObject row in rows)using(row){if(Convert.ToInt32(row["ProductType"])!=1)throw new Exception("Windows 클라이언트 전용입니다.");return new Version(Convert.ToString(row["Version"]));}throw new Exception("Windows 버전을 확인하지 못했습니다.");}
 public static string Quote(string arg) { if(arg.IndexOf('"')>=0 || arg.IndexOf('\r')>=0 || arg.IndexOf('\n')>=0) throw new ArgumentException("잘못된 경로"); return "\""+arg.TrimEnd('\\')+"\""; }
 /// <summary>Run a console tool; output goes to the log. A tool still running after <paramref name="timeoutMs"/> (default 30 min) is stopped and -1 returned.</summary>
 public static int Run(string exe,string args,Action<string> log,int timeoutMs=30*60*1000) {
  log(Path.GetFileName(exe)+" "+args);
  var pi=new ProcessStartInfo(exe,args) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage),StandardErrorEncoding=Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage)};
  using(var p=new Process {StartInfo=pi}) {
   p.OutputDataReceived+=(s,e)=>{if(e.Data!=null) log(e.Data);}; p.ErrorDataReceived+=(s,e)=>{if(e.Data!=null) log(e.Data);};
   p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
   if(!p.WaitForExit(timeoutMs)){try{p.Kill();}catch{}log("시간 초과로 중단: "+Path.GetFileName(exe)+" ("+(timeoutMs/60000)+"분)");return -1;}
   p.WaitForExit(); log("종료 코드: "+p.ExitCode); return p.ExitCode;
  }
 }
 public static string Pnp { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","pnputil.exe"); } }
 public static void RequireSuccess(int code) { if(code!=0 && code!=3010) throw new Exception("명령 실패 (코드 "+code+"). 로그를 확인하세요."); }
}
public static class Program {
 [STAThread] public static void Main(string[] args) {
  if(args.Length==4&&args[0]=="--build-package-db"){try{PackageFeed.BuildCatalog(args[1],args[2],args[3]);}catch(Exception ex){File.WriteAllText(args[3]+".error.txt",ex.ToString());Environment.ExitCode=1;}return;}
  if(args.Contains("--self-test")){SelfTest.Run();DriverCatalog.SelfTest();OnlineDrivers.SelfTest();TierSearch.SelfTest();DriverSources.SelfTest();DriverStatus.SelfTest();InstallSafety.SelfTest();LocalIndex.SelfTest();Connectivity.SelfTest();return;}
  // Maintainer: fill <dest> (normally the program's offline-pack folder) with the verified LAN/Wi-Fi packages of the bundled DB. Result/error is written to <dest>\offline-pack-result.txt.
  if(args.Length==2&&args[0]=="--build-offline-pack"){string dest=Path.GetFullPath(args[1]);try{string cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SellingPointDriverHelper","Packages");int count=PackageOffline.BuildPackOnly(AppDomain.CurrentDomain.BaseDirectory,dest,cache,CancellationToken.None,s=>{});File.WriteAllText(Path.Combine(dest,"offline-pack-result.txt"),"OK "+count,Encoding.UTF8);}catch(Exception ex){Directory.CreateDirectory(dest);File.WriteAllText(Path.Combine(dest,"offline-pack-result.txt"),"ERROR "+ex,Encoding.UTF8);Environment.ExitCode=1;}return;}
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);SystemTools.Connect();
  var auto=AutoOptions.Parse(args);
  try {
   if(!Environment.Is64BitProcess)throw new StartupException("Windows 10/11 64비트(Intel·AMD) 전용입니다.");
   // An x64 program also runs on Windows on ARM (emulation), where PROCESSOR_ARCHITECTURE reads AMD64; ask Windows for the real machine.
   if(NativeArm64())throw new StartupException("ARM 프로세서(Snapdragon 등) PC입니다. 이 프로그램은 Intel·AMD 64비트 PC용입니다.\n\nARM PC는 Windows가 드라이버를 설치합니다: 설정 → Windows 업데이트 → 고급 옵션 → 선택적 업데이트 → 드라이버 업데이트.");
   if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))throw new StartupException("Start.cmd를 실행해서 관리자 권한으로 열어 주세요.");
   bool created;using(var mutex=new Mutex(true,@"Local\SellingPointDriverHelper",out created)){if(!created)throw new StartupException("드라이버 도우미가 이미 열려 있어요.\n작업 표시줄에서 창을 확인하세요.");try{var form=new MainForm{StartAuto=auto};Application.Run(form);if(auto!=null)Environment.ExitCode=form.AutoExitCode;}finally{mutex.ReleaseMutex();}}
  }catch(Exception e){
   // Expected situations get their plain sentence; anything else also shows the details for a screenshot to the maintainer.
   if(auto==null)MessageBox.Show(e is StartupException?e.Message:"프로그램을 시작하지 못했어요. 이 창을 사진으로 찍어 제작자에게 보내 주세요.\n\n"+e,"셀링포인트 드라이버 도우미",MessageBoxButtons.OK,e is StartupException?MessageBoxIcon.Information:MessageBoxIcon.Error);
   else{try{string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SellingPointDriverHelper","Logs");Directory.CreateDirectory(dir);File.AppendAllText(Path.Combine(dir,"auto-error.txt"),DateTime.Now.ToString("s")+" "+e+Environment.NewLine,Encoding.UTF8);}catch{}Environment.ExitCode=AutoOptions.ExitCode(0,0,false,true);}
  }
 }
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsWow64Process2(IntPtr process,out ushort processMachine,out ushort nativeMachine);
 /// <summary>True on Windows on ARM, also when this x64 process runs under emulation (IsWow64Process2, Windows 10 1709+).</summary>
 static bool NativeArm64(){
  try{ushort process,native;if(IsWow64Process2(System.Diagnostics.Process.GetCurrentProcess().Handle,out process,out native))return native==0xAA64;}catch(EntryPointNotFoundException){}
  return String.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432"),"ARM64",StringComparison.OrdinalIgnoreCase)||String.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"),"ARM64",StringComparison.OrdinalIgnoreCase);
 }
}
/// <summary>A start-up condition the person can fix (already running, wrong kind of PC, not elevated): shown as its message only.</summary>
public sealed class StartupException : Exception {public StartupException(string message):base(message){}}
public static class SelfTest {
 static void Assert(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
 public static void Run(){
  Assert(IntPtr.Size==8,"x64 process");
  Assert(Marshal.SizeOf(typeof(Native.DevInfo))==32,"SP_DEVINFO_DATA layout");
  Assert(Marshal.SizeOf(typeof(Native.InstallParams))==584,"SP_DEVINSTALL_PARAMS_W layout");
  Assert(Marshal.SizeOf(typeof(Native.DriverInfo))==1568,"SP_DRVINFO_DATA_V2_W layout");
  Assert(Marshal.SizeOf(typeof(Native.DriverDetail))==1584,"SP_DRVINFO_DETAIL_DATA_W layout");
  Assert(PackageTransfer.LayoutOk(),"WIN32_FIND_DATAW layout");
  {string sys=Environment.GetFolderPath(Environment.SpecialFolder.System);if(!String.IsNullOrEmpty(sys)&&Directory.Exists(sys))Assert(!PackageTransfer.IsLink(sys),"an ordinary folder is not a link");}
  Assert(Marshal.SizeOf(typeof(Native.DrvInstallParams))==32,"SP_DRVINSTALL_PARAMS layout");
  Assert(Native.VersionText(0x0001000200030004UL)=="1.2.3.4","driver version decode");
  Assert(Backend.Quote("C:\\한글 폴더\\test.inf")=="\"C:\\한글 폴더\\test.inf\"","quoted path");
  bool rejected=false;try{Backend.Quote("a\"b");}catch(ArgumentException){rejected=true;}Assert(rejected,"quote injection rejected");
  string root=Path.Combine(Path.GetTempPath(),"SPDriverTest-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,"a"));Directory.CreateDirectory(Path.Combine(root,"b"));
  try{string f=Path.Combine(root,"a","test.inf");File.WriteAllText(f,"test");var dirs=Backend.Directories(root,CancellationToken.None,s=>{});Assert(dirs.Length==1&&dirs[0]==Path.Combine(root,"a"),"nested INF directory discovery");string hash=Native.Hash(f);File.WriteAllText(f,"changed");Assert(hash!=Native.Hash(f),"INF change detection");}finally{Directory.Delete(root,true);}
  Console.WriteLine("Self-tests complete. No device scan, driver installation or backup performed.");
 }
}
}
