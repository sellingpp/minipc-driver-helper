using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SellingPoint {
/// <summary>
/// Installation safety rules (clean-room, from Microsoft documentation and the safety practices published in the SDIO manual/changelog):
///  - a USB host-controller/hub/USB4 driver resets the USB bus: do not install it while the program itself runs from a USB/external drive;
///  - a network driver drops the connection: do not install it while the program runs from a network share;
///  - driver folders found on USB are copied to the local disk before installation, so a reset drive cannot interrupt the install;
///  - a user-maintained ignore list hides devices the user does not want to touch.
/// Pure logic (no WinForms) so the engine tests cover it.
/// </summary>
public static class InstallSafety {
 /// <summary>USB host controllers (PCI class 0C03), USB4/Thunderbolt routers, root hubs and generic hubs.</summary>
 public static bool IsUsbInfrastructure(Device d){
  var ids=(d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0]).Select(x=>(x??"").ToUpperInvariant()).ToArray();
  if(ids.Any(x=>x.StartsWith("PCI\\")&&(x.Contains("&CC_0C03")||x.Contains("&CC_0C0A"))))return true;
  if(ids.Any(x=>x.StartsWith("USB\\ROOT_HUB")||x.StartsWith("IUSB3\\ROOT_HUB")||x.StartsWith("USB4\\")||x=="USB\\USB20_HUB"||x=="USB\\USB30_HUB"||x.StartsWith("USB\\CLASS_09")))return true;
  return String.Equals(d.Class,"USB",StringComparison.OrdinalIgnoreCase)&&ids.Any(x=>x.StartsWith("PCI\\")||x.StartsWith("ACPI\\"));
 }
 public enum Location {SystemDrive,OtherLocalDrive,RemovableOrExternal,NetworkShare}
 /// <summary>Where the program runs from. External USB disks report as fixed drives, so any non-Windows drive is treated as possibly external.</summary>
 public static Location Where(string appDir,string windowsDir,Func<string,DriveType> driveType){
  if(appDir.StartsWith("\\\\"))return Location.NetworkShare;
  string root=RootOf(appDir),system=RootOf(windowsDir);
  if(String.Equals(root,system,StringComparison.OrdinalIgnoreCase))return Location.SystemDrive;
  DriveType t;try{t=driveType(root);}catch{t=DriveType.Unknown;}
  if(t==DriveType.Network)return Location.NetworkShare;
  if(t==DriveType.Removable)return Location.RemovableOrExternal;
  return Location.OtherLocalDrive;
 }
 /// <summary>"C:\" for a drive-letter path (independent of the host OS's path rules), else the platform root.</summary>
 static string RootOf(string path){path=path??"";if(path.Length>=2&&path[1]==':'&&Char.IsLetter(path[0]))return Char.ToUpperInvariant(path[0])+":\\";return Path.GetPathRoot(path)??"";}
 /// <summary>Warning text, or null when the selection is safe for where the program runs.</summary>
 /// <summary>Network setup classes (Net, NetClient, NetService, NetTrans): installing one can drop the connection the program runs from.</summary>
 /// <summary>
 /// Official driver page of the chip maker for a device nothing else covers (opened in the browser by the person; nothing is downloaded by the
 /// program). Only the chip makers that publish installers for any PC: AMD, Intel, NVIDIA. Null for everything else.
 /// </summary>
 public static string VendorDriverPage(Device d){
  foreach(string id in (d.HardwareIds??new string[0]).Select(DriverCatalog.Normalize)){
   if(id.StartsWith("PCI\\VEN_1002")||id.StartsWith("PCI\\VEN_1022")||id.StartsWith("ACPI\\AMDI")||id.StartsWith("ACPI\\VEN_AMDI")||id.StartsWith("HDAUDIO\\FUNC_01&VEN_1002"))return AmdPage;
   if(id.StartsWith("PCI\\VEN_8086")||id.StartsWith("ACPI\\INT")||id.StartsWith("ACPI\\VEN_INT")||id.StartsWith("USB\\VID_8087")||id.StartsWith("HDAUDIO\\FUNC_01&VEN_8086"))return "https://www.intel.com/content/www/us/en/support/detect.html";
   if(id.StartsWith("PCI\\VEN_10DE")||id.StartsWith("HDAUDIO\\FUNC_01&VEN_10DE"))return "https://www.nvidia.com/en-us/drivers/";
  }
  return null;
 }
 /// <summary>AMD's driver page (Korean). Its Auto-Detect and Install tool installs Ryzen chipset + Radeon graphics drivers and the AMD Software (Adrenalin) app.</summary>
 public const string AmdPage="https://www.amd.com/ko/support/download/drivers.html";
 /// <summary>
 /// The PC has AMD Radeon graphics (the GPU itself, not the HDMI audio parts): an AMD display device, or a VEN_1002 PCI device of display class 03.
 /// Exported device lists carry no class codes, so the device class counts too.
 /// </summary>
 public static bool AmdGraphics(IEnumerable<Device> devices){
  return (devices??new Device[0]).Any(d=>{var ids=(d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0]).Select(DriverCatalog.Normalize).ToArray();
   return ids.Any(i=>i.StartsWith("PCI\\VEN_1002&",StringComparison.Ordinal))&&(String.Equals(d.Class,"Display",StringComparison.OrdinalIgnoreCase)||ids.Any(i=>i.StartsWith("PCI\\VEN_1002&",StringComparison.Ordinal)&&i.Contains("&CC_03")));});
 }
 /// <summary>
 /// Optional tip about AMD's settings app (AMD Software: Adrenalin Edition). The helper installs drivers only; the app comes from AMD's own tool, which the
 /// person downloads and runs on amd.com (AMD allows downloads only from its site, and its terms are accepted in AMD's installer). Null when not relevant.
 /// <paramref name="amdToolShown"/>: the banner already offers AMD's tool for missing AMD drivers (the same tool installs the app too).
 /// </summary>
 public static string AmdSoftwareTip(bool amdGraphics,bool appInstalled,bool amdToolShown){return AmdSoftwareTip(amdGraphics,appInstalled,amdToolShown,DateTime.MinValue);}
 /// <param name="driverDate">Date of the AMD graphics driver now installed (shown so the person can see how old it is); MinValue = not known.</param>
 /// <remarks>Microsoft's servers carry AMD graphics drivers for boards with AMD's own subsystem ID (most mini PCs) much later than amd.com: on 2026-12-02
 /// the newest such upload was 32.0.21030.2001 of 2025-09-25, while AMD's 26.11.2 was 32.0.32029.2010; the newer uploads there are for Dell, Lenovo and HP
 /// laptops only. The chipset drivers on Microsoft's servers were as new as AMD's chipset package 8.09.28.1124.</remarks>
 public static string AmdSoftwareTip(bool amdGraphics,bool appInstalled,bool amdToolShown,DateTime driverDate){
  if(!amdGraphics||appInstalled)return null;
  if(amdToolShown)return "같은 AMD 도구로 최신 그래픽 드라이버와 설정 앱(AMD Software)도 함께 설치돼요.";
  return (driverDate!=DateTime.MinValue?"지금 그래픽 드라이버는 "+driverDate.ToString("yyyy년 M월")+"판이에요. ":"")
   +"미니PC용 AMD 그래픽 드라이버는 Microsoft 서버에 AMD 공식보다 늦게 올라와요. 최신 그래픽 드라이버와 설정 앱(AMD Software)이 필요하면 ["+AmdButton+"]를 누르세요(선택 사항). AMD 공식 사이트의 자동 감지 도구가 함께 설치해요.";
 }
 public const string AmdButton="AMD 최신 그래픽 받기";
 /// <summary>Installed date of the AMD Radeon graphics driver (DEVPKEY_Device_DriverDate); MinValue when there is none or it is not known.</summary>
 public static DateTime AmdGraphicsDriverDate(IEnumerable<Device> devices){
  var gpu=(devices??new Device[0]).Where(d=>AmdGraphics(new[]{d})&&!TierSearch.NeedsDriver(d)).OrderByDescending(d=>d.InstalledDate).FirstOrDefault();
  return gpu!=null?gpu.InstalledDate:DateTime.MinValue;
 }
 /// <summary>
 /// Devices Microsoft has no driver for, grouped by the chip maker's own detect-and-install tool, most devices first.
 /// On an AMD mini PC that is usually the graphics (older Ryzen: Microsoft only carries PC-maker-locked uploads), and AMD's
 /// Auto-Detect and Install tool covers Ryzen chipset + Radeon graphics in one go. The person downloads and runs it (and accepts AMD's terms) on AMD's site.
 /// </summary>
 public static List<VendorTool> VendorTools(IEnumerable<Device> devices){
  return (devices??new Device[0]).Select(VendorDriverPage).Where(p=>p!=null).GroupBy(p=>p).Select(g=>VendorTool.For(g.Key,g.Count()))
   .OrderByDescending(t=>t.Devices).ThenBy(t=>t.Vendor,StringComparer.Ordinal).ToList();
 }
 /// <summary>Chip maker of a device whose maker publishes drivers for any PC (AMD, Intel, NVIDIA), or null.</summary>
 public static string VendorName(Device d){string page=VendorDriverPage(d);return page==null?null:VendorTool.For(page,1).Vendor;}
 /// <summary>Windows' own driver-installation log.</summary>
 public static string SetupApiLog{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"INF","setupapi.dev.log");}}
 public static long LogLength(string path){try{return File.Exists(path)?new FileInfo(path).Length:0;}catch{return 0;}}
 /// <summary>
 /// Copy what Windows appended to a log since <paramref name="start"/> (read-only; at most the last <paramref name="maxBytes"/>), so a failed
 /// install can be diagnosed from our log folder; the system log
 /// itself is never modified here. Returns the copy's path, or null when nothing was added.
 /// </summary>
 public static string CopyLogTail(string path,long start,string dest,long maxBytes){
  try{
   if(!File.Exists(path))return null;
   using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
    long end=s.Length;if(end<start)start=0;if(end==start)return null;long from=Math.Max(start,end-maxBytes);s.Position=from;
    Directory.CreateDirectory(Path.GetDirectoryName(dest));using(var o=File.Create(dest)){var b=new byte[65536];long left=end-from;int n;while(left>0&&(n=s.Read(b,0,(int)Math.Min(b.Length,left)))>0){o.Write(b,0,n);left-=n;}}
   }
   return dest;
  }catch{return null;}
 }
 /// <summary>Keep only the newest <paramref name="keep"/> automatic driver backups (folder names are yyyyMMdd-HHmmss-fff time stamps).</summary>
 public static void PruneBackups(string root,int keep,Action<string> log){
  try{if(!Directory.Exists(root))return;foreach(var d in new DirectoryInfo(root).GetDirectories().OrderByDescending(x=>x.Name,StringComparer.Ordinal).Skip(keep)){try{d.Delete(true);log("오래된 자동 백업 정리: "+d.Name);}catch(Exception ex){log("백업 정리 실패: "+d.Name+" / "+ex.Message);}}}
  catch(Exception ex){log("백업 정리 실패: "+ex.Message);}
 }
 public static bool NetworkClass(string driverClass){string c=(driverClass??"").Trim();return new[]{"Net","NetClient","NetService","NetTrans"}.Any(x=>String.Equals(x,c,StringComparison.OrdinalIgnoreCase));}
 public static string Warning(Location where,IEnumerable<Device> selected){return Warning(where,selected,false);}
 /// <summary><paramref name="networkDriverSelected"/>: a selected package installs a network-class driver (checked from the driver's INF class, not only the device).</summary>
 public static string Warning(Location where,IEnumerable<Device> selected,bool networkDriverSelected){
  var list=selected.ToList();
  if(where==Location.RemovableOrExternal||where==Location.OtherLocalDrive){
   var usb=list.Where(IsUsbInfrastructure).ToList();
   if(usb.Count>0)return "이 프로그램이 USB/외장 드라이브(또는 Windows가 없는 드라이브)에서 실행 중인데, USB 컨트롤러·허브 드라이버가 선택되어 있습니다:\n"+String.Join("\n",usb.Take(5).Select(d=>"· "+TierSearch.FriendlyName(d)))+"\n\nUSB 컨트롤러 드라이버를 설치하면 USB 연결이 잠시 끊겨, 실행 중인 프로그램이 멈추거나 설치가 중단될 수 있습니다.\n프로그램 폴더를 바탕화면에 복사해서 다시 실행하는 것을 권장합니다.\n\n그래도 계속할까요?";
  }
  if(where==Location.NetworkShare){
   var net=list.Where(TierSearch.IsNetworkDevice).ToList();
   if(net.Count>0||networkDriverSelected)return "이 프로그램이 네트워크 공유 폴더에서 실행 중인데, 네트워크 드라이버가 선택되어 있습니다:\n"+String.Join("\n",net.Take(5).Select(d=>"· "+TierSearch.FriendlyName(d)))+"\n\n설치 중 네트워크가 끊기면 프로그램이 멈출 수 있습니다. 프로그램 폴더를 PC에 복사해서 실행하세요.\n\n그래도 계속할까요?";
  }
  return null;
 }
 /// <summary>Copy the INF's folder (with subfolders) into <paramref name="stagingRoot"/>, verify the INF hash, and return the local INF path.</summary>
 public static string StageInfFolder(string infPath,string expectedFingerprint,string stagingRoot,Func<string,string> fingerprint){
  string source=Path.GetDirectoryName(Path.GetFullPath(infPath));
  string key;using(var h=SHA256.Create())key=BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(source.ToUpperInvariant()))).Replace("-","").Substring(0,16);
  string dest=Path.Combine(stagingRoot,key);
  if(Directory.Exists(dest))Directory.Delete(dest,true);
  long total=0;Copy(source,dest,ref total);
  string local=Path.Combine(dest,Path.GetFileName(infPath));
  if(!File.Exists(local)||fingerprint(local)!=expectedFingerprint)throw new InvalidDataException("USB에서 복사한 INF가 검색 때와 다릅니다. 다시 검색하세요: "+infPath);
  return local;
 }
 const long MaxStaging=4L*1024*1024*1024;
 static void Copy(string source,string dest,ref long total){
  Directory.CreateDirectory(dest);
  foreach(string f in Directory.GetFiles(source)){total+=new FileInfo(f).Length;if(total>MaxStaging)throw new InvalidDataException("드라이버 폴더가 너무 큽니다 (4GB 초과): "+source);File.Copy(f,Path.Combine(dest,Path.GetFileName(f)),true);}
  foreach(string d in Directory.GetDirectories(source))if((File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)Copy(d,Path.Combine(dest,Path.GetFileName(d)),ref total);
 }

 // Ignore list: one hardware ID per line, '#' comments allowed. Stored per user (LocalAppData), never uploaded.
 public static HashSet<string> LoadIgnore(string file){
  var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  try{if(File.Exists(file))foreach(string line in File.ReadAllLines(file)){string t=line.Trim();if(t.Length>0&&!t.StartsWith("#"))set.Add(DriverCatalog.Normalize(t));}}catch{}
  return set;
 }
 public static bool Ignored(Device d,HashSet<string> ignore){return ignore.Count>0&&(d.HardwareIds??new string[0]).Any(h=>ignore.Contains(DriverCatalog.Normalize(h)));}
 public static void AddIgnore(string file,string hardwareId,string note){
  Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
  if(!File.Exists(file))File.WriteAllText(file,"# 셀링포인트 드라이버 도우미 · 무시할 장치 (하드웨어 ID 한 줄에 하나). 줄을 지우면 다시 표시됩니다.\r\n",Encoding.UTF8);
  File.AppendAllText(file,DriverCatalog.Normalize(hardwareId)+"\r\n# ↑ "+(note??"")+" · "+DateTime.Now.ToString("yyyy-MM-dd")+"\r\n",Encoding.UTF8);
 }
 public static string CatalogSearchUrl(string hardwareId){
  // Search the most useful form: drop REV/CC qualifiers so the catalog's full-text search finds every package for the device.
  string id=System.Text.RegularExpressions.Regex.Replace(hardwareId??"","&(REV|CC)_[0-9A-F]+.*$","",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
  return "https://www.catalog.update.microsoft.com/Search.aspx?q="+Uri.EscapeDataString(id);
 }

 public static void SelfTest(){
  var xhci=new Device{Class="USB",HardwareIds=new[]{"PCI\\VEN_1022&DEV_15D6&SUBSYS_15D61022","PCI\\VEN_1022&DEV_15D6&CC_0C0330"},CompatibleIds=new string[0]};
  var hub=new Device{Class="USB",HardwareIds=new[]{"USB\\ROOT_HUB30&VID_1022&PID_15D6"},CompatibleIds=new string[0]};
  var wifi=new Device{Class="",Problem=28,HardwareIds=new[]{"PCI\\VEN_14C3&DEV_0616&CC_0280"},CompatibleIds=new string[0]};
  var bt=new Device{Class="Bluetooth",HardwareIds=new[]{"USB\\VID_0E8D&PID_0616&MI_00"},CompatibleIds=new string[0]};
  if(!IsUsbInfrastructure(xhci)||!IsUsbInfrastructure(hub)||IsUsbInfrastructure(wifi)||IsUsbInfrastructure(bt))throw new Exception("USB infrastructure classification");
  Func<string,DriveType> types=r=>r.StartsWith("E")?DriveType.Removable:r.StartsWith("Z")?DriveType.Network:DriveType.Fixed;
  if(Where("C:\\Tools\\SP",@"C:\Windows",types)!=Location.SystemDrive||Where("E:\\SP",@"C:\Windows",types)!=Location.RemovableOrExternal||Where("D:\\SP",@"C:\Windows",types)!=Location.OtherLocalDrive||Where("\\\\nas\\sp",@"C:\Windows",types)!=Location.NetworkShare||Where("Z:\\sp",@"C:\Windows",types)!=Location.NetworkShare)throw new Exception("location");
  if(Warning(Location.SystemDrive,new[]{xhci,wifi})!=null||Warning(Location.RemovableOrExternal,new[]{wifi,bt})!=null||Warning(Location.RemovableOrExternal,new[]{xhci})==null||Warning(Location.NetworkShare,new[]{wifi})==null||Warning(Location.NetworkShare,new[]{xhci})!=null)throw new Exception("warnings");
  string root=Path.Combine(Path.GetTempPath(),"sp-safety-"+Guid.NewGuid().ToString("N"));
  try{
   string usb=Path.Combine(root,"usb","Drivers","lan");Directory.CreateDirectory(Path.Combine(usb,"x64"));File.WriteAllText(Path.Combine(usb,"lan.inf"),"[Version]");File.WriteAllText(Path.Combine(usb,"lan.cat"),"cat");File.WriteAllText(Path.Combine(usb,"x64","lan.sys"),"sys");
   Func<string,string> fp=f=>DriverCatalog.Fingerprint(f);string inf=Path.Combine(usb,"lan.inf");
   string local=StageInfFolder(inf,fp(inf),Path.Combine(root,"staging"),fp);
   if(!File.Exists(local)||!File.Exists(Path.Combine(Path.GetDirectoryName(local),"x64","lan.sys"))||local.StartsWith(usb))throw new Exception("staging copies the whole driver folder locally");
   bool threw=false;try{StageInfFolder(inf,"wrong",Path.Combine(root,"staging"),fp);}catch(InvalidDataException){threw=true;}if(!threw)throw new Exception("staging verifies the INF hash");
   string ign=Path.Combine(root,"hwid-ignore.txt");AddIgnore(ign,"pci\\ven_1022&dev_15d6&subsys_15d61022","test");var set=LoadIgnore(ign);
   if(!Ignored(xhci,set)||Ignored(wifi,set))throw new Exception("ignore list");
  }finally{try{Directory.Delete(root,true);}catch{}}
  if(!NetworkClass("NetService")||!NetworkClass("net")||NetworkClass("Display")||Warning(Location.NetworkShare,new[]{xhci},true)==null)throw new Exception("network driver classes");
  if(CatalogSearchUrl("PCI\\VEN_14C3&DEV_0616&SUBSYS_061614C3&REV_00")!="https://www.catalog.update.microsoft.com/Search.aspx?q=PCI%5CVEN_14C3%26DEV_0616%26SUBSYS_061614C3")throw new Exception("catalog search url");
  Device amdGpu=new Device{HardwareIds=new[]{"PCI\\VEN_1002&DEV_15E7&SUBSYS_00311F66&REV_C1"}},amdAudio=new Device{HardwareIds=new[]{"PCI\\VEN_1002&DEV_1637"}},acp=new Device{HardwareIds=new[]{"PCI\\VEN_1022&DEV_15E2"}},intel=new Device{HardwareIds=new[]{"PCI\\VEN_8086&DEV_A0E8"}},other=new Device{HardwareIds=new[]{"PCI\\VEN_1E0F&DEV_0001"}};
  var makers=VendorTools(new[]{intel,amdGpu,other,amdAudio,acp});
  if(makers.Count!=2||makers[0].Vendor!="AMD"||makers[0].Devices!=3||!makers[0].Page.StartsWith("https://www.amd.com/ko/")||makers[1].Vendor!="Intel"||makers[1].Devices!=1||!makers[0].Sentence.Contains("자동 감지 및 설치")||VendorName(other)!=null||VendorName(acp)!="AMD"||VendorTools(null).Count!=0)throw new Exception("chip maker tools for devices Microsoft has no driver for");
  Device radeon=new Device{Class="Display",HardwareIds=new[]{"PCI\\VEN_1002&DEV_1681&SUBSYS_00311F66&REV_13"}},radeonNoClass=new Device{Class="",HardwareIds=new[]{"PCI\\VEN_1002&DEV_15BF"},CompatibleIds=new[]{"PCI\\VEN_1002&CC_030000"}},hdmi=new Device{Class="MEDIA",HardwareIds=new[]{"PCI\\VEN_1002&DEV_1637"}},intelGpu=new Device{Class="Display",HardwareIds=new[]{"PCI\\VEN_8086&DEV_A7A0"}};
  if(!AmdGraphics(new[]{intelGpu,radeon})||!AmdGraphics(new[]{radeonNoClass})||AmdGraphics(new[]{hdmi,intelGpu})||AmdGraphics(null))throw new Exception("AMD graphics detection");
  if(AmdSoftwareTip(false,false,false)!=null||AmdSoftwareTip(true,true,false)!=null||!AmdSoftwareTip(true,false,false).Contains("["+AmdButton+"]")||AmdSoftwareTip(true,false,true).Contains("[")||VendorDriverPage(radeon)!=AmdPage)throw new Exception("AMD Software tip");
  radeon.InstalledDate=new DateTime(2025,9,25);
  if(!AmdSoftwareTip(true,false,false,AmdGraphicsDriverDate(new[]{hdmi,radeon})).Contains("2025년 9월판")||AmdGraphicsDriverDate(new[]{hdmi,intelGpu})!=DateTime.MinValue)throw new Exception("AMD graphics driver date in the tip");
  Console.WriteLine("PASS install safety: USB-controller/hub detection, external/network location warnings, local staging of USB driver folders with hash check, ignore list, catalog search link");
 }
}
/// <summary>A chip maker's own driver tool shown in the result banner.</summary>
public sealed class VendorTool {
 public string Vendor,Button,Sentence,Page;public int Devices;
 public static VendorTool For(string page,int devices){
  if(page.Contains("amd.com"))return new VendorTool{Vendor="AMD",Page=page,Devices=devices,Button="AMD 공식 드라이버 받기",Sentence="AMD 장치 "+devices+"개는 AMD 공식 사이트의 '자동 감지 및 설치' 도구로 설치하세요(칩셋·그래픽을 한 번에)."};
  if(page.Contains("intel."))return new VendorTool{Vendor="Intel",Page=page,Devices=devices,Button="Intel 드라이버 도우미",Sentence="Intel 장치 "+devices+"개는 Intel 공식 사이트의 '드라이버 및 지원 도우미'로 설치하세요."};
  return new VendorTool{Vendor="NVIDIA",Page=page,Devices=devices,Button="NVIDIA 드라이버 받기",Sentence="NVIDIA 장치 "+devices+"개는 NVIDIA 공식 사이트에서 그래픽 드라이버를 받으세요."};
 }
}
}
