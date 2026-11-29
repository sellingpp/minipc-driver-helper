using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;

namespace SellingPoint {
/// <summary>
/// Pure decision logic for the three-tier mini-PC search:
///   tier 1  registered model profile  → which devices belong to the model
///   tier 2  signed package DB          → official packages (bundled offline-pack first, then official download)
///   tier 3  Windows Update (WUA)       → anything the DB does not cover, only when the PC is online
/// Kept free of WinForms/COM so the engine tests can exercise it.
/// </summary>
public static class TierSearch {
 internal static Func<bool> NetworkProbe=()=>NetworkInterface.GetIsNetworkAvailable();
 /// <summary>True when at least one non-loopback adapter is up. A PC whose LAN/Wi-Fi driver is missing reports false.</summary>
 public static bool Online(){try{return NetworkProbe();}catch{return false;}}

 public static string BundledRoot(string app){return Path.Combine(app,"offline-pack");}
 public static bool HasBundledPack(string app){string root=BundledRoot(app);return Directory.Exists(root)&&Directory.GetFiles(root).Any(f=>f.EndsWith(".cab",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".zip",StringComparison.OrdinalIgnoreCase));}

 /// <summary>offline-pack folders found on USB/other drives during the last search (user-prepared LAN packs). Never written by the program itself.</summary>
 public static List<string> ExtraPackRoots=new List<string>();
 public static List<string> PackRoots(string app){var list=new List<string>{BundledRoot(app)};list.AddRange(ExtraPackRoots);return list;}
 /// <summary>Program folder of the current search (for the bundled offline-pack).</summary>
 public static string AppRoot;
 /// <summary>Package present in a local pack (USB driver folder or the program's offline-pack), i.e. installable without internet.</summary>
 public static bool LocallyAvailableAnywhere(DriverPackage p){if(p==null)return false;if(ExtraPackRoots.Any(r=>PackageOffline.Exists(p,r)))return true;return AppRoot!=null&&PackageOffline.Exists(p,BundledRoot(AppRoot));}
 /// <summary>Package usable without internet: shipped in offline-pack, on a USB pack, or already verified into the local cache.</summary>
 public static bool LocallyAvailable(DriverPackage p,string app,string cache){
  return PackRoots(app).Any(root=>PackageOffline.Exists(p,root))||PackageOffline.Exists(p,cache);
 }
 /// <summary>Among Windows-verified local INF candidates for one device pick the newest driver version (then newest date).</summary>
 public static Candidate BestLocal(IEnumerable<Candidate> candidates){
  // Windows order: lowest rank (as SetupAPI computed it), then newest date, then highest version.
  // Among equally ranked INFs the folder name breaks the tie: vendor ZIPs often hold Win7/Win8/x86 copies next to the Windows 10/11 one.
  // The rank is compared as SetupAPI means it (unsigned): unsigned/untrusted drivers rank 0x8000xxxx and up, which is negative as an int
  // and would otherwise come before every signed driver.
  return candidates.OrderBy(c=>unchecked((uint)c.Rank)).ThenBy(c=>FolderPenalty(c.Path)).ThenByDescending(c=>DriverCatalog.ParseDate(c.Date)).ThenByDescending(c=>PackageSelection.VersionOf(c.Version)).ThenBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
 }

 static readonly System.Text.RegularExpressions.Regex OlderWindows=new System.Text.RegularExpressions.Regex(@"(?<![a-z0-9])(?:win(?:dows)?|w)[ _\-]?(?:7|8|8\.1|81|xp|vista|2000|2k)(?![0-9])|(?<![a-z0-9])(?:winxp|vista)(?![a-z0-9])",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 static readonly System.Text.RegularExpressions.Regex CurrentWindows=new System.Text.RegularExpressions.Regex(@"(?<![a-z0-9])(?:win(?:dows)?|w)[ _\-]?(?:10|11)(?![0-9])",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 static readonly System.Text.RegularExpressions.Regex OtherArchitecture=new System.Text.RegularExpressions.Regex(@"(?<![a-z])(?:x86(?![_\-]?64)|i386|32[ _\-]?bit|win32|arm64|arm)(?![a-z0-9])",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 /// <summary>
 /// Tie-breaker for USB driver folders with the same Windows rank: 0 = folder names Windows 10/11 or nothing,
 /// 1 = folder names only an older Windows (Win7/8/XP/Vista), 2 = folder names another processor type (x86/32-bit/ARM).
 /// Only folder names are read, never the file name.
 /// </summary>
 public static int FolderPenalty(string path){
  path=path??"";int cut=Math.Max(path.LastIndexOf('\\'),path.LastIndexOf('/'));string dir=cut>0?path.Substring(0,cut):""; // host-independent (tests run off Windows)
  if(OtherArchitecture.IsMatch(dir))return 2;
  return OlderWindows.IsMatch(dir)&&!CurrentWindows.IsMatch(dir)?1:0;
 }
 // Device Manager problem codes in plain Korean (Microsoft "Device Manager error messages"). Unknown codes keep the number only.
 static readonly Dictionary<int,string> Problems=new Dictionary<int,string>{
  {1,"구성이 잘못됨"},{3,"드라이버 손상 또는 메모리 부족"},{10,"장치를 시작할 수 없음"},{12,"사용할 리소스가 부족함"},{14,"재부팅해야 작동함"},{18,"드라이버를 다시 설치해야 함"},
  {19,"레지스트리 구성 정보 손상"},{21,"장치 제거 중 · 재부팅 필요"},{22,"사용 안 함으로 설정됨"},{24,"장치가 없거나 드라이버가 일부 빠짐"},{28,"드라이버가 설치되지 않음"},
  {29,"BIOS/펌웨어에서 꺼져 있음"},{31,"드라이버를 불러오지 못함"},{32,"드라이버 서비스가 꺼져 있음"},{33,"필요한 리소스를 정하지 못함"},{34,"수동 구성 필요"},{35,"BIOS 정보 부족"},
  {37,"드라이버 초기화 실패"},{38,"이전 드라이버가 아직 메모리에 있음 · 재부팅 필요"},{39,"드라이버 파일이 손상되었거나 없음"},{40,"드라이버 서비스 정보가 잘못됨"},{41,"드라이버는 불러왔지만 장치를 찾지 못함"},
  {42,"같은 장치가 중복으로 잡힘"},{43,"장치가 문제를 보고해 중지됨"},{44,"프로그램이나 서비스가 장치를 끔"},{45,"지금 연결되어 있지 않음"},{47,"안전 제거 준비됨 · 다시 꽂으세요"},
  {48,"알려진 문제로 Windows가 드라이버를 차단함"},{49,"레지스트리 용량 초과"},{52,"드라이버 서명을 확인할 수 없음"},{54,"장치 오류 후 재설정 중"}};
 public static string ProblemText(int code){string text;return Problems.TryGetValue(code,out text)?text+" (코드 "+code+")":"장치 오류 (코드 "+code+")";}
 // Problem codes where installing the driver again (same or another version) is a reasonable repair; restart, resource, BIOS and
 // "not present" codes are left out (a driver does not fix them).
 static readonly HashSet<int> ReinstallCodes=new HashSet<int>{1,3,10,18,19,31,32,37,39,40,41,43,48,52};
 /// <summary>A device that has a driver but reports a driver problem: shown with its candidates so the driver can be reinstalled (never auto-selected unless a candidate is a better match).</summary>
 public static bool Reinstallable(Device d){return d.Problem!=0&&!Accessory(d)&&!NeedsDriver(d)&&ReinstallCodes.Contains(d.Problem)&&(d.HardwareIds??new string[0]).Length>0;}
 /// <summary>Codes that clear after a restart without installing anything.</summary>
 public static bool RestartFixes(int code){return code==14||code==21||code==38||code==47;}
 /// <summary>
 /// Install order inside one run: chipset/system devices first (they create the buses other devices hang off), then storage, network
 /// (to get online as early as possible), graphics, audio, Bluetooth and the rest. Lower runs first.
 /// </summary>
 public static int InstallPriority(Device d){
  string cls=(d.Class??"").ToUpperInvariant();
  var ids=(d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0]).Select(x=>(x??"").ToUpperInvariant()).ToArray();
  Func<string,bool> pciClass=cc=>ids.Any(x=>x.StartsWith("PCI\\")&&x.Contains("&CC_"+cc));
  if(cls=="SYSTEM"||cls=="SECURITYDEVICES"||cls=="SMBUS"||pciClass("06")||pciClass("08")||pciClass("0C05")||pciClass("10")||pciClass("11")||ids.Any(x=>x.StartsWith("ACPI\\")))return 0;
  if(cls=="HDC"||cls=="SCSIADAPTER"||pciClass("01"))return 1;
  if(cls=="NET"||IsNetworkDevice(d))return 2;
  if(cls=="DISPLAY"||pciClass("03"))return 3;
  if(cls=="MEDIA"||cls=="AUDIOENDPOINT"||pciClass("04")||ids.Any(x=>x.StartsWith("HDAUDIO\\")))return 4;
  if(cls=="BLUETOOTH"||pciClass("0D11")||ids.Any(x=>x.StartsWith("USB\\VID_0E8D&PID_0616")))return 5;
  return 6;
 }
 /// <summary>Is this a network-class driver (LAN/Wi-Fi)? Used to prioritise connectivity recovery.</summary>
 public static bool IsNetwork(DriverRecord d){return String.Equals(d.Class,"Net",StringComparison.OrdinalIgnoreCase);}
 /// <summary>Network adapter, including one without any driver (class is empty then): PCI base class 02 = network controller (CC_0200 Ethernet, CC_0280 Wi-Fi).</summary>
 public static bool IsNetworkDevice(Device d){return String.Equals(d.Class,"Net",StringComparison.OrdinalIgnoreCase)||(d.HardwareIds??new string[0]).Any(h=>h.StartsWith("PCI\\",StringComparison.OrdinalIgnoreCase)&&h.IndexOf("&CC_02",StringComparison.OrdinalIgnoreCase)>=0);}
 /// <summary>Physical wired adapter that already works with the Windows inbox driver: plugging in a cable is the quickest way online.</summary>
 /// <summary>Wi-Fi adapter (PCI network controller subclass 80) that already has a working driver: connecting to a network is all that is missing.</summary>
 public static bool WorkingWifiAdapter(IEnumerable<Device> inventory){return inventory.Any(d=>d.Problem==0&&String.Equals(d.Class,"Net",StringComparison.OrdinalIgnoreCase)&&(d.HardwareIds??new string[0]).Any(h=>h.StartsWith("PCI\\",StringComparison.OrdinalIgnoreCase)&&h.IndexOf("&CC_0280",StringComparison.OrdinalIgnoreCase)>=0));}
 public static bool WorkingWiredAdapter(IEnumerable<Device> inventory){return inventory.Any(d=>d.Problem==0&&String.Equals(d.Class,"Net",StringComparison.OrdinalIgnoreCase)&&(d.HardwareIds??new string[0]).Any(h=>h.StartsWith("PCI\\",StringComparison.OrdinalIgnoreCase)&&h.IndexOf("&CC_0200",StringComparison.OrdinalIgnoreCase)>=0));}

 static bool MicrosoftProvider(string provider){return String.Equals((provider??"").Trim(),"Microsoft",StringComparison.OrdinalIgnoreCase);}
 static bool InfIs(Device d,params string[] names){string inf=System.IO.Path.GetFileName(d.Inf??"");return names.Any(n=>String.Equals(inf,n,StringComparison.OrdinalIgnoreCase));}
 /// <summary>Graphics running on "Microsoft Basic Display Adapter": no error code, but no real driver either (clean install, GPU driver not yet installed).</summary>
 public static bool GenericDisplay(Device d){return d.Problem==0&&((String.Equals(d.Class,"Display",StringComparison.OrdinalIgnoreCase)&&InfIs(d,"display.inf","basicdisplay.inf"))||ClassCodeBinding(d,"PCI\\CC_03"));}
 /// <summary>
 /// The installed driver was bound through a bare class-code ID (e.g. "PCI\CC_0300" = any VGA-compatible controller) rather than the device's own ID.
 /// Windows reports that ID as the driver's MatchingDeviceId; such a device still needs its real driver.
 /// </summary>
 public static bool ClassCodeBinding(Device d,string prefix){string m=DriverCatalog.Normalize(d.MatchingId);return m.StartsWith(prefix,StringComparison.Ordinal)&&m.IndexOf("VEN_",StringComparison.Ordinal)<0;}
 /// <summary>Audio codec on the inbox "High Definition Audio Device" driver: works, but the vendor driver adds jack detection/features.</summary>
 public static bool GenericAudio(Device d){return d.Problem==0&&((InfIs(d,"hdaudio.inf")&&(d.HardwareIds??new string[0]).Any(h=>h.StartsWith("HDAUDIO\\FUNC_01",StringComparison.OrdinalIgnoreCase)))||DriverCatalog.Normalize(d.MatchingId)=="HDAUDIO\\FUNC_01");}
 /// <summary>
 /// Device that has no working driver: code 28 (none installed), or a start/hardware error while only a generic Microsoft driver is loaded
 /// (e.g. MediaTek Bluetooth on inbox bth.inf = code 43), or graphics on the basic display driver.
 /// </summary>
 public static bool NeedsDriver(Device d){
  if(Accessory(d)||HardwareFault(d))return false;
  if(d.Problem==28)return true;
  if(new[]{1,10,18,31,37,39,43}.Contains(d.Problem)&&(MicrosoftProvider(d.Provider)||String.IsNullOrWhiteSpace(d.Inf)))return true;
  return GenericDisplay(d);
 }
 /// <summary>
 /// Windows could not even identify what is plugged in (USB\DEVICE_DESCRIPTOR_FAILURE, USB\RESET_FAILURE, USB\UNKNOWN …): a bad cable, port or device.
 /// No driver exists for these IDs, so they are not "missing drivers" and nobody is sent looking for one.
 /// </summary>
 public static bool HardwareFault(Device d){return (d.HardwareIds??new string[0]).Select(DriverCatalog.Normalize).Any(h=>h=="USB\\UNKNOWN"||System.Text.RegularExpressions.Regex.IsMatch(h,@"^USB\\[A-Z_]*FAILURE$"));}
 static readonly string[] AccessoryBuses={"BTHENUM\\","BTHLE\\","BTHLEDEVICE\\","BTHHFENUM\\","USBPRINT\\","DOT4PRT\\","DOT4\\","WSDPRINT\\","SWD\\PRINTENUM\\"};
 /// <summary>
 /// Something connected TO the PC rather than part of it: services of a paired Bluetooth phone/headset, USB or IEEE-1284.4 printers, network printers.
 /// They often show "no driver" without anything being wrong with the PC, and a generic match would install the wrong thing,
 /// so they are not counted as missing PC drivers and are never auto-selected (the device list still shows them).
 /// </summary>
 public static bool Accessory(Device d){return new[]{d.Id??""}.Concat(d.HardwareIds??new string[0]).Any(x=>AccessoryBuses.Any(b=>(x??"").StartsWith(b,StringComparison.OrdinalIgnoreCase)));}
 /// <summary>Windows inbox driver (INF shipped with Windows, not a third-party oemNN.inf).</summary>
 public static bool InboxDriver(Device d){string inf=System.IO.Path.GetFileName((d.Inf??"").Trim());return inf.Length>0&&inf.EndsWith(".inf",StringComparison.OrdinalIgnoreCase)&&!inf.StartsWith("oem",StringComparison.OrdinalIgnoreCase);}
 /// <summary>A vendor package should replace the current driver even if the version number is lower (generic Microsoft driver vs vendor numbering).</summary>
 public static bool PreferVendor(Device d){return NeedsDriver(d)||GenericAudio(d);}
 public static bool VendorPackage(DriverRecord r){return !MicrosoftProvider(r.Provider);}
 // Result groups for the status line. After a format an AMD mini PC mostly needs the AMD chipset/graphics drivers plus Wi-Fi/Bluetooth;
 // LAN and the audio codec usually already work on Windows' own drivers (Windows 11). Intel PCs spread over more Intel packages.
 public const string GroupAmd="AMD 칩셋·그래픽",GroupIntel="Intel 칩셋·그래픽",GroupNvidia="NVIDIA 그래픽",GroupWireless="와이파이·블루투스",GroupLan="랜",GroupAudio="오디오",GroupOther="기타";
 static readonly string[] GroupOrder={GroupAmd,GroupIntel,GroupNvidia,GroupWireless,GroupLan,GroupAudio,GroupOther};
 static readonly System.Text.RegularExpressions.Regex WirelessText=new System.Text.RegularExpressions.Regex(@"wi-?fi|wireless|wlan|802\.11|bluetooth|블루투스|무선",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 static bool Is(string a,string b){return String.Equals(a??"",b,StringComparison.OrdinalIgnoreCase);}
 /// <summary>
 /// Plain-language group of a device: wireless first (Bluetooth class, Wi-Fi class code, or a Wi-Fi/Bluetooth driver name), then LAN, then the chip maker
 /// (AMD/Intel/NVIDIA — HDMI audio and the audio co-processor count as the maker's), then other audio (codecs), else 기타.
 /// <paramref name="driverClass"/> and <paramref name="text"/> come from the chosen driver (device lists from other PCs carry no class codes).
 /// </summary>
 public static string Group(Device d,string driverClass,string text){
  var ids=(d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0]).Select(DriverCatalog.Normalize).ToArray();
  string cls=d.Class??"";
  bool bt=Is(cls,"Bluetooth")||Is(driverClass,"Bluetooth")||ids.Any(i=>i.StartsWith("USB\\CLASS_E0&SUBCLASS_01",StringComparison.Ordinal)||i.StartsWith("BTH",StringComparison.Ordinal));
  bool net=Is(cls,"Net")||Is(driverClass,"Net")||Is(driverClass,"Networking")||ids.Any(i=>i.Contains("&CC_02")||i.StartsWith("PCI\\CC_02",StringComparison.Ordinal));
  bool unknownKind=cls.Length==0&&String.IsNullOrEmpty(driverClass);
  if(bt||ids.Any(i=>i.Contains("CC_0280"))||((net||unknownKind)&&WirelessText.IsMatch(text??"")))return GroupWireless;
  if(net)return GroupLan;
  string vendor=InstallSafety.VendorName(d);
  if(vendor=="AMD")return GroupAmd;if(vendor=="Intel")return GroupIntel;if(vendor!=null)return GroupNvidia;
  if(Is(cls,"MEDIA")||Is(driverClass,"MEDIA")||ids.Any(i=>i.StartsWith("HDAUDIO\\",StringComparison.Ordinal)))return GroupAudio;
  return GroupOther;
 }
 /// <summary>"AMD 칩셋·그래픽 7개 · 와이파이·블루투스 2개 · 기타 2개" in a fixed order; empty groups are left out.</summary>
 public static string GroupSummary(IEnumerable<string> groups){
  var counts=(groups??new string[0]).GroupBy(g=>g).ToDictionary(g=>g.Key,g=>g.Count());
  return String.Join(" · ",GroupOrder.Concat(counts.Keys.Except(GroupOrder)).Where(counts.ContainsKey).Select(g=>g+" "+counts[g]+"개"));
 }
 // Plain-language hints for devices common in AMD/Intel mini PCs. A device without a driver often has an empty name in Windows.
 static readonly string[][] KnownDevices={
  new[]{"ACPI\\AMDI0100","AMD 전원 관리 장치 (PMF) · AMD 칩셋 드라이버"},new[]{"ACPI\\VEN_AMDI&DEV_0100","AMD 전원 관리 장치 (PMF) · AMD 칩셋 드라이버"},
  new[]{"ACPI\\AMDI0052","AMD 전원 정책 장치 (PPM Provisioning) · AMD 칩셋 드라이버"},new[]{"ACPI\\VEN_AMDI&DEV_0052","AMD 전원 정책 장치 (PPM Provisioning) · AMD 칩셋 드라이버"},
  new[]{"ACPI\\AMDI0030","AMD GPIO 컨트롤러"},new[]{"ACPI\\AMDI0010","AMD I2C 컨트롤러"},
  new[]{"PCI\\VEN_1022&DEV_1649","AMD 보안 프로세서 (PSP)"},new[]{"PCI\\VEN_1022&DEV_15DF","AMD 보안 프로세서 (PSP)"},new[]{"PCI\\VEN_1022&DEV_790B","AMD SMBus (칩셋)"},
  new[]{"PCI\\VEN_14C3&DEV_0616","MediaTek MT7922 와이파이"},new[]{"PCI\\VEN_14C3&DEV_0608","MediaTek MT7921 와이파이"},new[]{"USB\\VID_0E8D","MediaTek 블루투스"},
  new[]{"PCI\\VEN_10EC&DEV_8125","Realtek 2.5G 유선 랜"},new[]{"PCI\\VEN_10EC&DEV_8168","Realtek 1G 유선 랜"},new[]{"PCI\\VEN_10EC&DEV_B852","Realtek 와이파이"},new[]{"USB\\VID_0BDA","Realtek 블루투스/USB"},
  new[]{"PCI\\VEN_8086&DEV_125C","Intel I226 2.5G 유선 랜"},new[]{"PCI\\VEN_8086&DEV_15F3","Intel I225 2.5G 유선 랜"},new[]{"USB\\VID_8087","Intel 블루투스"},
  new[]{"PCI\\VEN_1022&DEV_15C7","AMD 보안 프로세서 (PSP)"},new[]{"ACPI\\AMDI0009","AMD 절전 장치 (Micro PEP) · AMD 칩셋 드라이버"},new[]{"ACPI\\VEN_AMDI&DEV_0009","AMD 절전 장치 (Micro PEP) · AMD 칩셋 드라이버"},
  new[]{"PCI\\VEN_1022&DEV_14EC","AMD PCI 장치 (칩셋)"},new[]{"PCI\\VEN_1022&DEV_15E4","AMD 센서 허브 (SFH)"},new[]{"PCI\\VEN_1022&DEV_164A","AMD 센서 허브 (SFH)"},
  new[]{"PCI\\VEN_1022&DEV_15E2","AMD 오디오 보조 프로세서 (ACP)"},new[]{"PCI\\VEN_1022&DEV_1502","AMD NPU (AI 가속기)"},
  new[]{"PCI\\VEN_1002&DEV_1637","AMD HD 오디오 컨트롤러 (HDMI 소리)"},new[]{"PCI\\VEN_1002&DEV_1640","AMD HD 오디오 컨트롤러 (HDMI 소리)"},new[]{"PCI\\VEN_1022&DEV_15E3","AMD HD 오디오 컨트롤러"},
  new[]{"PCI\\VEN_1002","AMD Radeon 그래픽"},new[]{"PCI\\VEN_8086&DEV_A7","Intel 그래픽"},
  new[]{"HDAUDIO\\FUNC_01&VEN_1002","AMD HDMI 오디오"},new[]{"HDAUDIO\\FUNC_01&VEN_8086","Intel HDMI 오디오"},new[]{"HDAUDIO\\FUNC_01&VEN_10DE","NVIDIA HDMI 오디오"},new[]{"HDAUDIO\\FUNC_01&VEN_10EC","Realtek 오디오"},
  new[]{"PCI\\VEN_14C3&DEV_7925","MediaTek MT7925 와이파이"},new[]{"PCI\\VEN_14C3&DEV_0717","MediaTek MT7925 와이파이"},new[]{"PCI\\VEN_10EC&DEV_C852","Realtek 와이파이"},new[]{"PCI\\VEN_10EC&DEV_B851","Realtek 와이파이"},new[]{"PCI\\VEN_10EC&DEV_C822","Realtek 와이파이"},new[]{"PCI\\VEN_10EC&DEV_C821","Realtek 와이파이"},
  new[]{"PCI\\VEN_10EC&DEV_8126","Realtek 5G 유선 랜"},new[]{"PCI\\VEN_8086&DEV_2723","Intel 와이파이"},new[]{"PCI\\VEN_8086&DEV_2725","Intel 와이파이"},new[]{"PCI\\VEN_8086&DEV_272B","Intel 와이파이"},
  new[]{"USB\\VID_05AC&PID_12A8","아이폰 (USB 테더링)"}};
 static readonly string[][] PciClasses={new[]{"CC_0280","무선랜(와이파이)"},new[]{"CC_0200","유선 랜"},new[]{"CC_0300","그래픽"},new[]{"CC_0403","오디오"},new[]{"CC_0C05","SMBus"},new[]{"CC_1080","암호화/보안 장치"},new[]{"CC_0D11","블루투스"}};
 public static string Hint(Device d){
  var ids=(d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0]).Select(DriverCatalog.Normalize).ToArray();
  foreach(var k in KnownDevices)if(ids.Any(id=>id.StartsWith(k[0],StringComparison.OrdinalIgnoreCase)&&(k[0].StartsWith("ACPI")?id.Length==k[0].Length:true)))return k[1];
  foreach(var c in PciClasses)if(ids.Any(id=>id.StartsWith("PCI\\")&&id.IndexOf("&"+c[0],StringComparison.OrdinalIgnoreCase)>=0))return c[1];
  return null;
 }
 /// <summary>Name for the device list: Windows name plus a plain hint, or the hint/first hardware ID when Windows reports no name.</summary>
 public static string FriendlyName(Device d){
  string hint=Hint(d);string name=(d.Name??"").Trim();
  if(name.Length==0)return hint??((InstallSafety.VendorName(d)??"이름 없는")+" 장치 · "+((d.HardwareIds??new string[0]).FirstOrDefault()??d.Id));
  return hint==null||name.IndexOf(hint,StringComparison.OrdinalIgnoreCase)>=0?name:name+" · "+hint;
 }
 public static string GenericLabel(Device d){if(Accessory(d)&&d.Problem!=0)return "외부 기기 (블루투스로 연결한 휴대폰·이어폰, 프린터 등) · PC 드라이버 문제 아님";return GenericDisplay(d)?"Windows 기본 화면 드라이버 · 그래픽 드라이버 필요":GenericAudio(d)?"Windows 기본 오디오 드라이버 · 제조사 드라이버 권장":null;}

 /// <summary>
 /// Devices that still need a driver after tiers 1–2 (see NeedsDriver) and have no DB candidate.
 /// These are the only devices for which tier 3 (Windows Update) and tier 4 (USB material) are consulted.
 /// </summary>
 public static List<Device> Uncovered(IEnumerable<Device> inventory,IEnumerable<string> coveredDeviceIds){
  var covered=new HashSet<string>(coveredDeviceIds??new string[0],StringComparer.OrdinalIgnoreCase);
  return inventory.Where(d=>NeedsDriver(d)&&!covered.Contains(d.Id)).ToList();
 }

 /// <summary>Windows Update rows that apply to one of the uncovered devices (exact hardware-ID or compatible-ID match).</summary>
 public static List<OnlineDriver> RelevantOnline(IEnumerable<OnlineDriver> rows,List<Device> uncovered){
  return rows.Where(u=>!OnlineDrivers.Firmware(u.Class,u.Title)&&OnlineDrivers.MatchDevices(u.HardwareId,uncovered).Count>0)
             .GroupBy(u=>u.Key).Select(g=>g.First()).ToList();
 }

 /// <summary>
 /// Auto-select Windows Update rows for devices that need a driver: exact hardware-ID match only, one candidate per device, never firmware.
 /// Unlike QuickSelection (general tab) a device with a generic-driver error (e.g. Bluetooth code 43) is eligible, because NeedsDriver already limited the set.
 /// </summary>
 /// <summary>A Windows Update row counts for a device when its ID is one of the device's hardware IDs, or a compatible ID that still names the device model (PCI VEN&amp;DEV, USB VID&amp;PID …).</summary>
 public static bool SpecificFor(OnlineDriver u,Device d){string rid=DriverCatalog.Normalize(u.HardwareId);return (d.HardwareIds??new string[0]).Any(id=>DriverCatalog.Normalize(id)==rid)||(DriverCatalog.SpecificId(rid)&&(d.CompatibleIds??new string[0]).Any(id=>DriverCatalog.Normalize(id)==rid));}
 /// <summary>
 /// A driver found in USB material is pre-selected only when Windows matched it through an ID that names the device model and it is signed
 /// (signature byte of the SetupAPI rank 0x00): a stray backup that matches only a class code (PCI\CC_0300, USB\Class_E0) stays manual.
 /// </summary>
 public static bool LocalAutoSelect(Candidate c){
  if(c==null||c.Device==null||c.Rank==Int32.MaxValue||(c.Rank&unchecked((int)0xFF000000))!=0)return false;
  return (NeedsDriver(c.Device)||PreferVendor(c.Device))&&DriverCatalog.SpecificMatch(DriverCatalog.IdentifierScore(c.Rank),c.Device.HardwareIds,c.Device.CompatibleIds);
 }
 /// <summary>USB candidate preferred over the catalog candidate for the same device: better identifier score, or the same score and a newer driver date.</summary>
 public static bool PreferLocal(Candidate local,CatalogChoice cat){
  int a=DriverCatalog.IdentifierScore(local.Rank),b=cat.Rank;if(a!=b)return a<b;
  DateTime d;bool known=DateTime.TryParse(local.Date??"",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out d);
  return known&&d.Date>cat.Entry.Released.Date;
 }
 public static HashSet<string> AutoSelect(List<OnlineDriver> relevant,List<Device> uncovered){
  var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  Func<OnlineDriver,Device,bool> specificFor=SpecificFor;
  foreach(var row in relevant){
   if(OnlineDrivers.Firmware(row.Class,row.Title))continue;
   var exact=uncovered.Where(d=>specificFor(row,d)).ToList();
   if(exact.Count==0||!exact.All(NeedsDriver))continue;
   bool ambiguous=exact.Any(d=>relevant.Count(other=>!OnlineDrivers.Firmware(other.Class,other.Title)&&specificFor(other,d))>1);
   if(!ambiguous)result.Add(row.Key);
  }
  return result;
 }

 public static void SelfTest(){
  var net=new Device{Id="PCI\\A\\1",Name="LAN",Class="Net",Problem=28,HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125"},CompatibleIds=new string[0]};
  var audio=new Device{Id="HDAUDIO\\B\\1",Name="Audio",Class="MEDIA",Problem=28,HardwareIds=new[]{"HDAUDIO\\FUNC_01&VEN_10EC&DEV_0269"},CompatibleIds=new string[0]};
  var ok=new Device{Id="PCI\\C\\1",Name="OK",Class="Net",Problem=0,HardwareIds=new[]{"PCI\\VEN_8086&DEV_125C"},CompatibleIds=new string[0]};
  var uncovered=Uncovered(new[]{net,audio,ok},new[]{net.Id});
  if(uncovered.Count!=1||uncovered[0]!=audio)throw new Exception("Uncovered: only problem-28 devices without a DB candidate");
  var rows=new List<OnlineDriver>{new OnlineDriver{Id="a",Revision=1,Title="Realtek Audio 6.0.9000.1",Class="MEDIA",HardwareId="hdaudio\\func_01&ven_10ec&dev_0269"},new OnlineDriver{Id="b",Revision=1,Title="Realtek Net 10.70",Class="Net",HardwareId="PCI\\VEN_10EC&DEV_8125"},new OnlineDriver{Id="c",Revision=1,Title="System BIOS 1.2",Class="Firmware",HardwareId="HDAUDIO\\FUNC_01&VEN_10EC&DEV_0269"}};
  var relevant=RelevantOnline(rows,uncovered);
  if(relevant.Count!=1||relevant[0].Id!="a")throw new Exception("RelevantOnline: covered device and firmware must be excluded");
  if(!AutoSelect(relevant,uncovered).Contains("a:1"))throw new Exception("AutoSelect: unambiguous exact match selected");
  var summary=new Summary{Online=false,Missing=2,MissingNetwork=1,LocalCandidates=1};if(!summary.Text("M").Contains("로컬/USB 자료에서 먼저"))throw new Exception("Offline summary");
  summary=new Summary{Online=true,Missing=2,DbCandidates=1,OnlineCandidates=1};if(!summary.Text("M").Contains("Windows Update 후보 1개"))throw new Exception("Online summary");
  var best=BestLocal(new[]{new Candidate{Path="b.inf",Version="10.50.0.1",Date="2024-01-01"},new Candidate{Path="a.inf",Version="10.70.0.2",Date="2023-01-01"},new Candidate{Path="c.inf",Version="10.70.0.2",Date="2025-01-01"}});
  if(best.Path!="c.inf")throw new Exception("BestLocal: equal rank → newest date");
  best=BestLocal(new[]{new Candidate{Path="new.inf",Version="9.0.0.0",Date="2026-01-01",Rank=0xFF2000},new Candidate{Path="oem.inf",Version="1.0.0.0",Date="2020-01-01",Rank=0xFF0001}});
  if(best.Path!="oem.inf")throw new Exception("BestLocal: better rank beats newer date (Windows rule)");
  if(BestLocal(new Candidate[0])!=null)throw new Exception("BestLocal empty");
  best=BestLocal(new[]{new Candidate{Path="E:\\Realtek\\WIN7\\rt640x64.inf",Version="7.200.0.0",Date="2025-06-01",Rank=0xFF0000},new Candidate{Path="E:\\Realtek\\WIN10\\rt25cx21x64.inf",Version="10.70.0.0",Date="2025-01-01",Rank=0xFF0000}});
  if(best.Path.IndexOf("WIN10",StringComparison.Ordinal)<0)throw new Exception("BestLocal: equal rank → Windows 10/11 folder before a newer Win7 copy");
  if(FolderPenalty("E:\\pack\\Win7_x64\\a.inf")!=1||FolderPenalty("E:\\pack\\Win10_x64\\a.inf")!=0||FolderPenalty("E:\\pack\\x86\\a.inf")!=2||FolderPenalty("E:\\pack\\x86_64\\a.inf")!=0||FolderPenalty("E:\\pack\\Win7_Win10\\a.inf")!=0||FolderPenalty("E:\\drivers\\lan\\win7.inf")!=0||FolderPenalty("E:\\Windows 11\\Wifi\\a.inf")!=0||FolderPenalty("E:\\WinXP\\a.inf")!=1||FolderPenalty("E:\\amd64\\a.inf")!=0||FolderPenalty("E:\\Win10_32bit\\a.inf")!=2)throw new Exception("FolderPenalty markers");
  best=BestLocal(new[]{new Candidate{Path="E:\\x86\\a.inf",Version="1.0.0.0",Date="2025-01-01",Rank=0xFF0000},new Candidate{Path="E:\\Win7\\b.inf",Version="1.0.0.0",Date="2024-01-01",Rank=0xFF2000}});
  if(best.Path.IndexOf("x86",StringComparison.Ordinal)<0)throw new Exception("BestLocal: rank stays first, the folder only breaks ties");
  var gpu=new Device{Id="PCI\\G\\1",Class="Display",Problem=0,Inf="display.inf",Provider="Microsoft",HardwareIds=new[]{"PCI\\VEN_1002&DEV_1681"},CompatibleIds=new string[0]};
  var gpuOk=new Device{Id="PCI\\G\\2",Class="Display",Problem=0,Inf="oem12.inf",Provider="Advanced Micro Devices, Inc.",HardwareIds=new[]{"PCI\\VEN_1002&DEV_1681"},CompatibleIds=new string[0]};
  var bt=new Device{Id="USB\\B\\1",Class="Bluetooth",Problem=43,Inf="bth.inf",Provider="Microsoft",HardwareIds=new[]{"USB\\VID_0E8D&PID_0616&MI_00"},CompatibleIds=new string[0]};
  var btVendor=new Device{Id="USB\\B\\2",Class="Bluetooth",Problem=43,Inf="oem3.inf",Provider="MediaTek",HardwareIds=new[]{"USB\\VID_0E8D&PID_0616&MI_00"},CompatibleIds=new string[0]};
  var hda=new Device{Id="HDAUDIO\\H\\1",Class="MEDIA",Problem=0,Inf="hdaudio.inf",Provider="Microsoft",HardwareIds=new[]{"HDAUDIO\\FUNC_01&VEN_10EC&DEV_0269"},CompatibleIds=new string[0]};
  if(!NeedsDriver(gpu)||NeedsDriver(gpuOk)||!NeedsDriver(bt)||NeedsDriver(btVendor)||NeedsDriver(hda)||!PreferVendor(hda)||!NeedsDriver(net))throw new Exception("NeedsDriver/PreferVendor classification");
  if(GenericLabel(gpu)==null||GenericLabel(gpuOk)!=null)throw new Exception("GenericLabel");
  var wifi=new Device{Id="PCI\\W\\1",Class="",Problem=28,HardwareIds=new[]{"PCI\\VEN_14C3&DEV_0616&SUBSYS_061614C3","PCI\\VEN_14C3&DEV_0616&CC_0280"},CompatibleIds=new string[0]};
  var lan=new Device{Id="PCI\\L\\1",Class="Net",Problem=0,Inf="rtcx21x64.inf",Provider="Microsoft",HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125&CC_0200"},CompatibleIds=new string[0]};
  var wan=new Device{Id="SWD\\MSRRAS\\1",Class="Net",Problem=0,HardwareIds=new[]{"ms_ndiswanip"},CompatibleIds=new string[0]};
  if(!IsNetworkDevice(wifi)||IsNetworkDevice(gpu)||!WorkingWiredAdapter(new[]{wifi,lan})||WorkingWiredAdapter(new[]{wifi,wan}))throw new Exception("Network device detection");
  var wifiOk=new Device{Id="PCI\\W\\2",Class="Net",Problem=0,Inf="oem3.inf",Provider="MediaTek",HardwareIds=new[]{"PCI\\VEN_14C3&DEV_0616&SUBSYS_061614C3","PCI\\VEN_14C3&DEV_0616&CC_0280"},CompatibleIds=new string[0]};
  if(!WorkingWifiAdapter(new[]{wifiOk,wan})||WorkingWifiAdapter(new[]{wifi,lan,wan}))throw new Exception("Working Wi-Fi adapter detection");
  var u2=Uncovered(new[]{gpu,gpuOk,bt,hda},new string[0]);if(u2.Count!=2||!u2.Contains(gpu)||!u2.Contains(bt))throw new Exception("Uncovered: generic display and code-43 generic BT");
  var wu=new List<OnlineDriver>{new OnlineDriver{Id="g",Revision=1,Title="AMD Display 32.0",Class="Display",HardwareId="PCI\\VEN_1002&DEV_1681"},new OnlineDriver{Id="b",Revision=2,Title="MediaTek Bluetooth",Class="Bluetooth",HardwareId="USB\\VID_0E8D&PID_0616&MI_00"}};
  var auto=AutoSelect(RelevantOnline(wu,u2),u2);if(!auto.Contains("g:1")||!auto.Contains("b:2"))throw new Exception("AutoSelect for generic display and BT 43");
  if(FriendlyName(new Device{Name="",HardwareIds=new[]{"ACPI\\VEN_AMDI&DEV_0100","ACPI\\AMDI0100"}})!="AMD 전원 관리 장치 (PMF) · AMD 칩셋 드라이버")throw new Exception("FriendlyName ACPI");
  if(FriendlyName(new Device{Name="PCI 암호화/암호 해독 컨트롤러",HardwareIds=new[]{"PCI\\VEN_1022&DEV_1649&SUBSYS_16491022"}})!="PCI 암호화/암호 해독 컨트롤러 · AMD 보안 프로세서 (PSP)")throw new Exception("FriendlyName suffix");
  if(!FriendlyName(new Device{Name=null,HardwareIds=new[]{"PCI\\VEN_1234&DEV_0001&CC_0280"}}).Contains("와이파이")||!FriendlyName(new Device{Name="",Id="X\\Y",HardwareIds=new[]{"FOO\\BAR"}}).Contains("FOO\\BAR"))throw new Exception("FriendlyName fallback");
  if(FriendlyName(new Device{Name="",HardwareIds=new[]{"ACPI\\AMDI01000"}}).Contains("PMF"))throw new Exception("FriendlyName ACPI exact");
  var phone=new Device{Id="BTHENUM\\{0000111F-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\\7&1",Class="",Problem=28,HardwareIds=new[]{"BTHENUM\\{0000111f-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&7205"},CompatibleIds=new string[0]};
  var printer=new Device{Id="USBPRINT\\HPDESKJET\\1",Class="",Problem=28,HardwareIds=new[]{"USBPRINT\\HPDeskJet_2700C2B7"},CompatibleIds=new[]{"GENERIC_PRINTER"}};
  if(!Accessory(phone)||!Accessory(printer)||Accessory(bt)||Accessory(net)||NeedsDriver(phone)||NeedsDriver(printer)||GenericLabel(phone)==null||Uncovered(new[]{phone,printer,net},new string[0]).Count!=1)throw new Exception("Bluetooth-service/printer accessories are not missing PC drivers");
  if(ProblemText(43).IndexOf("중지",StringComparison.Ordinal)<0||ProblemText(28).IndexOf("코드 28",StringComparison.Ordinal)<0||ProblemText(999)!="장치 오류 (코드 999)"||!RestartFixes(14)||RestartFixes(28))throw new Exception("problem code text");
  var psp=new Device{Class="",HardwareIds=new[]{"PCI\\VEN_1022&DEV_1649&CC_108000"},CompatibleIds=new string[0]};var pmf=new Device{Class="",HardwareIds=new[]{"ACPI\\AMDI0100"},CompatibleIds=new string[0]};
  var order=new[]{gpu,hda,bt,wifi,pmf,psp}.OrderBy(InstallPriority).ToList();
  if(InstallPriority(psp)!=0||InstallPriority(pmf)!=0||order.IndexOf(wifi)>order.IndexOf(gpu)||order.IndexOf(gpu)>order.IndexOf(hda)||order.IndexOf(hda)>order.IndexOf(bt))throw new Exception("install order: chipset → network → graphics → audio → Bluetooth");
  var vga=new Device{Class="Display",Problem=0,Inf="oem5.inf",Provider="Microsoft",MatchingId="pci\\cc_0300",HardwareIds=new[]{"PCI\\VEN_1002&DEV_15BF"},CompatibleIds=new[]{"PCI\\CC_0300"}};
  var radeon=new Device{Class="Display",Problem=0,Inf="oem7.inf",Provider="Advanced Micro Devices, Inc.",MatchingId="pci\\ven_1002&dev_15bf",HardwareIds=new[]{"PCI\\VEN_1002&DEV_15BF"},CompatibleIds=new[]{"PCI\\CC_0300"}};
  var hdaGeneric=new Device{Class="MEDIA",Problem=0,Inf="oem2.inf",Provider="Microsoft",MatchingId="hdaudio\\func_01",HardwareIds=new[]{"HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257"},CompatibleIds=new[]{"HDAUDIO\\FUNC_01"}};
  if(!GenericDisplay(vga)||GenericDisplay(radeon)||!NeedsDriver(vga)||!GenericAudio(hdaGeneric)||!PreferVendor(hdaGeneric))throw new Exception("generic driver detected from the class-code MatchingDeviceId");
  var broken=new Device{Id="PCI\\R\\1",Class="Net",Problem=43,Inf="oem9.inf",Provider="Realtek",HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125"},CompatibleIds=new string[0]};
  var restart=new Device{Id="PCI\\R\\2",Class="Net",Problem=14,Inf="oem9.inf",Provider="Realtek",HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125"},CompatibleIds=new string[0]};
  var disabled=new Device{Id="PCI\\R\\3",Class="Net",Problem=22,Inf="oem9.inf",Provider="Realtek",HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125"},CompatibleIds=new string[0]};
  if(!Reinstallable(broken)||Reinstallable(restart)||Reinstallable(disabled)||Reinstallable(bt)||Reinstallable(net)||Reinstallable(phone))throw new Exception("reinstallable driver problems");
  var amdGpu=new Device{Id="PCI\\G\\9",Class="Display",Problem=0,Inf="display.inf",Provider="Microsoft",HardwareIds=new[]{"PCI\\VEN_1002&DEV_15BF&SUBSYS_00011F66&REV_C1","PCI\\VEN_1002&DEV_15BF&CC_030000"},CompatibleIds=new[]{"PCI\\VEN_1002&DEV_15BF&REV_C1","PCI\\VEN_1002&DEV_15BF","PCI\\VEN_1002&CC_030000","PCI\\CC_0300"}};
  var wuRows=new List<OnlineDriver>{new OnlineDriver{Id="r",Revision=1,Title="AMD Display",Class="Display",HardwareId="PCI\\VEN_1002&DEV_15BF"},new OnlineDriver{Id="v",Revision=1,Title="Generic VGA",Class="Display",HardwareId="PCI\\CC_0300"}};
  var wuAuto=AutoSelect(RelevantOnline(wuRows,new List<Device>{amdGpu}),new List<Device>{amdGpu});
  if(!wuAuto.Contains("r:1")||wuAuto.Contains("v:1"))throw new Exception("Windows Update: VEN&DEV compatible ID auto-selected, class code not");
  if(!InboxDriver(new Device{Inf="hdaudio.inf"})||InboxDriver(new Device{Inf="oem12.inf"})||InboxDriver(new Device{Inf=""}))throw new Exception("inbox vs third-party driver");
  var probe=NetworkProbe;try{NetworkProbe=()=>{throw new Exception();};if(Online())throw new Exception("Online() must fail closed");}finally{NetworkProbe=probe;}
  // Result groups: the device list of a freshly formatted GMKtec M8 (exported IDs carry no class codes, so the chosen driver's class/name decides Wi-Fi vs LAN)
  Func<string,string,string[],Device> dev=(id,cls,compat)=>new Device{Id=id,Class=cls,HardwareIds=new[]{id},CompatibleIds=compat??new string[0]};
  if(Group(dev("ACPI\\VEN_AMDI&DEV_0100","",null),"System","")!=GroupAmd||Group(dev("PCI\\VEN_1002&DEV_1681&SUBSYS_00311F66&REV_13","Display",null),"Display","")!=GroupAmd
   ||Group(dev("HDAUDIO\\FUNC_01&VEN_1002&DEV_AA01&SUBSYS_00AA0100&REV_1008","MEDIA",null),"MEDIA","")!=GroupAmd
   ||Group(dev("PCI\\VEN_14C3&DEV_0616&SUBSYS_061614C3&REV_00","",null),"Net","MediaTek Wi-Fi 6E MT7922 (RZ616) 160MHz Wireless LAN Card")!=GroupWireless
   ||Group(dev("PCI\\VEN_14C3&DEV_0616&SUBSYS_061614C3&REV_00","",new[]{"PCI\\VEN_14C3&CC_028000"}),"","")!=GroupWireless
   ||Group(dev("USB\\VID_0E8D&PID_0616&REV_0100&MI_00","Bluetooth",null),"","")!=GroupWireless
   ||Group(dev("USB\\VID_8087&PID_0026","",new[]{"USB\\Class_E0&SubClass_01&Prot_01"}),"","")!=GroupWireless
   ||Group(dev("PCI\\VEN_10EC&DEV_8125&SUBSYS_012310EC&REV_05","Net",null),"Net","Realtek PCIe 2.5GbE Family Controller")!=GroupLan
   ||Group(dev("PCI\\VEN_8086&DEV_125C","",new[]{"PCI\\VEN_8086&CC_020000"}),"","")!=GroupLan
   ||Group(dev("HDAUDIO\\FUNC_01&VEN_10EC&DEV_0269&SUBSYS_1F660103&REV_1002","MEDIA",null),"MEDIA","")!=GroupAudio
   ||Group(dev("PCI\\VEN_8086&DEV_A0E8","",null),"System","")!=GroupIntel||Group(dev("PCI\\VEN_10DE&DEV_2504","Display",null),"Display","")!=GroupNvidia
   ||Group(dev("PCI\\VEN_1E0F&DEV_0001","",null),"","")!=GroupOther)throw new Exception("result groups");
  if(FriendlyName(new Device{Name="",HardwareIds=new[]{"ACPI\\VEN_INTC&DEV_10EC"}})!="Intel 장치 · ACPI\\VEN_INTC&DEV_10EC"||!FriendlyName(new Device{Name="",HardwareIds=new[]{"PCI\\VEN_1E0F&DEV_0001"}}).StartsWith("이름 없는 장치 · "))throw new Exception("unnamed device shows its chip maker");
  if(GroupSummary(new[]{GroupWireless,GroupAmd,GroupOther,GroupAmd,GroupWireless,GroupAmd})!="AMD 칩셋·그래픽 3개 · 와이파이·블루투스 2개 · 기타 1개"||GroupSummary(new string[0])!="")throw new Exception("group summary order");
  Console.WriteLine("PASS result groups (AMD/Intel/NVIDIA, Wi-Fi·Bluetooth, LAN, audio) and summary");
  Console.WriteLine("PASS three-tier search: uncovered devices, generic display/BT-43/audio classification, accessories (BT services/printers), problem-code text, install order, class-code generic drivers, reinstallable driver problems, Windows Update relevance/auto-select, offline summary");
 }
 public sealed class Summary {
  public bool Online,BundledPack;public int Missing,DbCandidates,LocalCandidates,OnlineCandidates,MissingNetwork,UsbCandidates,UsbSources,CatalogCandidates;
  public string Text(string model){
   var s=new System.Text.StringBuilder();
   s.Append(model).Append(" · 미설치 ").Append(Missing).Append("개");
   if(!Online){
    s.Append(" · 인터넷 없음");
    if(UsbCandidates>0)s.Append(" · USB 자료 후보 ").Append(UsbCandidates).Append("개");
    if(MissingNetwork>0)s.Append(" → 네트워크 드라이버 ").Append(MissingNetwork).Append("개를 ").Append(LocalCandidates+UsbCandidates>0?"로컬/USB 자료에서 먼저 설치하세요.":"로컬에서 찾지 못했습니다. '인터넷 연결 방법' 버튼을 눌러 휴대폰 USB 테더링이나 USB 백업을 이용하세요.");
    else s.Append(" · 로컬 패키지 ").Append(LocalCandidates+UsbCandidates).Append("개만 설치할 수 있습니다. 인터넷 연결 후 다시 검색하세요.");
    return s.ToString();
   }
   s.Append(" · DB 후보 ").Append(DbCandidates).Append("개");
   if(CatalogCandidates>0)s.Append(" · Microsoft 카탈로그 후보 ").Append(CatalogCandidates).Append("개");
   if(OnlineCandidates>0)s.Append(" · Windows Update 후보 ").Append(OnlineCandidates).Append("개");
   s.Append(". 자동 선택된 항목은 모델 버튼/설치 버튼으로 설치됩니다.");
   return s.ToString();
  }
 }
}
}
