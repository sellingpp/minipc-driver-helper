using System;
using System.Linq;

namespace SellingPoint {
/// <summary>How a candidate compares to the driver Windows has installed — rank first, then age (date, then version), as Windows itself decides.</summary>
public enum MatchKind { Missing, Better, Same, Worse }
public enum AgeKind { Newer, Current, Older, Unknown }

/// <summary>
/// Classification and default selection policy.
/// Policy (clean-room, from Microsoft's documented driver selection and the SDIO manual's published defaults):
///   - missing device           → select (exact hardware-ID match, single best candidate)
///   - better match than installed → select unless the candidate is older than the installed driver, or it matches only through
///                                   one of the device's compatible IDs (a generic class match such as PCI\CC_0300 must never replace a driver on its own)
///   - same match, newer        → shown, selected only when the user opts in ("newer is not always better")
///   - same match, current/older, or worse match → hidden in normal mode (history mode still lists them)
/// </summary>
public static class DriverStatus {
 public const int UnknownRank=-1;
 public static MatchKind Match(Device d,int candidateRank){
  if(TierSearch.NeedsDriver(d))return MatchKind.Missing;
  int installed=d.InstalledRank;
  if(candidateRank==Int32.MaxValue)return TierSearch.PreferVendor(d)?MatchKind.Better:MatchKind.Same;
  if(installed<0){
   if(TierSearch.PreferVendor(d))return MatchKind.Better; // generic Microsoft driver vs vendor package counts as better
   // Windows did not report DriverRank: estimate the installed driver's identifier score from its MatchingDeviceId (the ID Windows matched).
   // Only the identifier part is compared.
   int estimate=EstimatedIdentifierScore(d);if(estimate<0)return MatchKind.Same;
   int candidateId=DriverCatalog.IdentifierScore(candidateRank);return candidateId<estimate?MatchKind.Better:candidateId>estimate?MatchKind.Worse:MatchKind.Same;
  }
  // Compare without the signature byte: catalog packages are signed, and an unsigned installed driver ranks worse anyway.
  long cand=candidateRank&0x00FFFFFF,inst=installed&0x00FFFFFF;
  if((installed&unchecked((int)0xFF000000))!=0&&cand<=inst)return MatchKind.Better; // installed driver is not trusted-signed
  return cand<inst?MatchKind.Better:cand>inst?MatchKind.Worse:MatchKind.Same;
 }
 /// <summary>Best-case identifier score of the installed driver from its MatchingDeviceId: position in the hardware IDs (0x0000+i) or compatible IDs (0x2000+j); -1 when unknown.</summary>
 public static int EstimatedIdentifierScore(Device d){
  string m=DriverCatalog.Normalize(d.MatchingId);if(m.Length==0)return -1;
  var hw=d.HardwareIds??new string[0];for(int i=0;i<hw.Length&&i<0x1000;i++)if(DriverCatalog.Normalize(hw[i])==m)return i;
  var cp=d.CompatibleIds??new string[0];for(int j=0;j<cp.Length&&j<0x1000;j++)if(DriverCatalog.Normalize(cp[j])==m)return 0x2000+j;
  return -1;
 }
 public static AgeKind Age(Device d,DateTime candidateDate,string candidateVersion){
  // No driver, or only Windows' generic driver (basic display, inbox HD Audio): the vendor package is the upgrade whatever its number says
  // (Microsoft's inbox audio driver carries the Windows build number, e.g. 10.0.26100.1, a vendor's is lower).
  if(TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d))return AgeKind.Newer;
  if(d.InstalledDate!=DateTime.MinValue&&candidateDate!=DateTime.MinValue&&d.InstalledDate.Date!=candidateDate.Date)return candidateDate.Date>d.InstalledDate.Date?AgeKind.Newer:AgeKind.Older;
  Version a,b;if(!Version.TryParse(candidateVersion??"",out a)||!Version.TryParse(d.Version??"",out b))return d.InstalledDate==DateTime.MinValue?AgeKind.Unknown:AgeKind.Current;
  return a>b?AgeKind.Newer:a<b?AgeKind.Older:AgeKind.Current;
 }
 /// <summary>Row visibility including devices whose driver reports a problem: those are always listed so the driver can be reinstalled.</summary>
 public static bool Visible(Device d,MatchKind m,AgeKind a){return TierSearch.Reinstallable(d)||Visible(m,a);}
 public static string Label(Device d,MatchKind m,AgeKind a,int candidateRank){
  string text=Label(m,a);
  if((m==MatchKind.Better||m==MatchKind.Missing)&&candidateRank!=Int32.MaxValue&&!DriverCatalog.SpecificMatch(candidateRank,d.HardwareIds,d.CompatibleIds))text+=" (분류 ID로만 일치 · 직접 선택)";
  return TierSearch.Reinstallable(d)?TierSearch.ProblemText(d.Problem)+" · 다시 설치해 볼 수 있음 (직접 선택) · "+text:text;
 }
 /// <summary>Should the row appear at all in normal (non-history) mode?</summary>
 public static bool Visible(MatchKind m,AgeKind a){
  if(m==MatchKind.Missing||m==MatchKind.Better)return true;
  return m==MatchKind.Same&&(a==AgeKind.Newer||a==AgeKind.Unknown);
 }
 public static bool AutoSelect(MatchKind m,AgeKind a,int candidateRank,bool competing,bool includeNewer){
  if(competing)return false;
  switch(m){
   case MatchKind.Missing:return DriverCatalog.HardwareIdMatch(candidateRank);
   case MatchKind.Better:return a!=AgeKind.Older&&DriverCatalog.HardwareIdMatch(candidateRank);
   case MatchKind.Same:return includeNewer&&a==AgeKind.Newer&&DriverCatalog.HardwareIdMatch(candidateRank);
   default:return false;
  }
 }
 /// <summary>Device-aware selection: the auto-install bar is a match through an ID that names this device model (see DriverCatalog.SpecificMatch).</summary>
 public static bool AutoSelect(Device d,MatchKind m,AgeKind a,int candidateRank,bool competing,bool includeNewer){return AutoSelect(d,m,a,candidateRank,competing,includeNewer,false);}
 /// <param name="sameDriver">The candidate is a newer version of the driver already installed (see <see cref="SameDriverNewer"/>): selected like the maker's own installer would.</param>
 public static bool AutoSelect(Device d,MatchKind m,AgeKind a,int candidateRank,bool competing,bool includeNewer,bool sameDriver){
  if(competing||!DriverCatalog.SpecificMatch(candidateRank,d.HardwareIds,d.CompatibleIds))return false;
  switch(m){
   case MatchKind.Missing:return true;
   case MatchKind.Better:return a!=AgeKind.Older;
   case MatchKind.Same:return (includeNewer||sameDriver)&&a==AgeKind.Newer;
   default:return false;
  }
 }
 /// <summary>
 /// A newer version of the same maker's driver than the one installed: same match (checked by the caller), same provider, not Microsoft's own
 /// driver, newer by date and not lower by version. AMD's, Intel's and Realtek's installers update these without asking, and on the real firebat F1
 /// (2026-11-30) leaving them as an opt-in kept AMD GPIO on Windows' 2.2.0.71 (AMD: 2.2.0.137) and the 2.5G LAN on the version from an old USB pack.
 /// A driver of another provider for the same chip stays a choice ("정상 장치도 새 버전으로 업데이트").
 /// </summary>
 public static bool SameDriverNewer(Device d,string candidateProvider,string candidateVersion,AgeKind a){return SameDriverNewer(d,candidateProvider,candidateVersion,null,a);}
 /// <param name="candidateInf">The candidate's INF file name. When the installed driver's own INF name is known (Device.OriginalInf) they must be the same:
 /// Realtek's USB LAN rtucx22x64.inf and rtu53cx22x64.inf are both "Realtek" but different drivers.</param>
 public static bool SameDriverNewer(Device d,string candidateProvider,string candidateVersion,string candidateInf,AgeKind a){
  if(a!=AgeKind.Newer||TierSearch.NeedsDriver(d)||d.Problem!=0)return false;
  string mine=ProviderKey(d.Provider),theirs=ProviderKey(candidateProvider);
  if(mine.Length==0||mine!=theirs||mine.StartsWith("MICROSOFT"))return false;
  string installedInf=d.OriginalInf,offerInf=System.IO.Path.GetFileName((candidateInf??"").Replace('/','\\'));
  if(!String.IsNullOrEmpty(installedInf)&&offerInf.Length>0&&!String.Equals(installedInf,offerInf,StringComparison.OrdinalIgnoreCase))return false;
  Version have,offer;if(Version.TryParse(d.Version??"",out have)&&Version.TryParse(candidateVersion??"",out offer)&&offer<have)return false;
  return true;
 }
 /// <summary>"Advanced Micro Devices, Inc." and "Advanced Micro Devices Inc" are the same provider; "AMD" is kept apart (a different INF family).</summary>
 static string ProviderKey(string provider){var s=new System.Text.StringBuilder();foreach(char c in (provider??"").ToUpperInvariant())if(Char.IsLetterOrDigit(c))s.Append(c);string k=s.ToString();if(k.EndsWith("INC"))k=k.Substring(0,k.Length-3);if(k.EndsWith("CORP"))k=k.Substring(0,k.Length-4);if(k.EndsWith("CORPORATION"))k=k.Substring(0,k.Length-11);return k;}
 public static string Label(MatchKind m,AgeKind a,int candidateRank){
  string text=Label(m,a);
  if(m==MatchKind.Better&&a!=AgeKind.Older&&candidateRank!=Int32.MaxValue&&!DriverCatalog.HardwareIdMatch(candidateRank))text+=" (호환 ID로만 일치 · 직접 선택)";
  return text;
 }
 public static string Label(MatchKind m,AgeKind a){
  switch(m){
   case MatchKind.Missing:return "드라이버 없음 · 설치 필요";
   case MatchKind.Better:return a==AgeKind.Older?"더 정확히 맞는 드라이버 (날짜는 더 오래됨 · 직접 선택)":"더 정확히 맞는 드라이버";
   case MatchKind.Worse:return a==AgeKind.Newer?"새 버전이지만 덜 맞는 드라이버":"덜 맞는 드라이버";
   default:return a==AgeKind.Newer?"새 버전 (선택 사항)":a==AgeKind.Older?"설치된 것보다 오래됨":a==AgeKind.Current?"같은 버전":"버전 비교 불가";
  }
 }
 public static void SelfTest(){
  Func<int,int,string,string,DateTime,Device> dev=(problem,rank,inf,version,date)=>new Device{Id="X",Class="Net",Problem=problem,InstalledRank=rank,Inf=inf,Provider="Vendor",Version=version,InstalledDate=date,HardwareIds=new[]{"PCI\\VEN_1&DEV_2"},CompatibleIds=new string[0]};
  var d2025=new DateTime(2025,1,1);
  // missing
  var missing=dev(28,UnknownRank,"","",DateTime.MinValue);
  if(Match(missing,0xFF0000)!=MatchKind.Missing||!AutoSelect(MatchKind.Missing,AgeKind.Newer,0xFF0000,false,false)||AutoSelect(MatchKind.Missing,AgeKind.Newer,0xFF2000,false,false))throw new Exception("missing: hardware-ID match auto, compatible-only not");
  // better match: installed generic compatible-ID driver (0xFF3000) vs vendor exact (0xFF0001)
  var generic=dev(0,0x00FF3000,"oem1.inf","10.0.1.0",d2025);
  if(Match(generic,0xFF0001)!=MatchKind.Better||!AutoSelect(MatchKind.Better,AgeKind.Newer,0xFF0001,false,false))throw new Exception("better match auto-selected");
  if(Label(MatchKind.Better,AgeKind.Older).IndexOf("직접",StringComparison.Ordinal)<0||AutoSelect(MatchKind.Better,AgeKind.Older,1,false,false))throw new Exception("better but older is manual");
  // better only through a device compatible ID (e.g. generic class code): shown, never auto-selected
  if(Match(generic,0xFF2000)!=MatchKind.Better||AutoSelect(MatchKind.Better,AgeKind.Newer,0xFF2000,false,false)||Label(MatchKind.Better,AgeKind.Newer,0xFF2000).IndexOf("호환 ID",StringComparison.Ordinal)<0||Label(MatchKind.Better,AgeKind.Newer,0xFF0001).IndexOf("호환",StringComparison.Ordinal)>=0)throw new Exception("compatible-ID-only better match is manual");
  // same rank, newer date: optional
  var same=dev(0,0x00FF0000,"oem2.inf","1.0.0.0",d2025);
  if(Match(same,0xFF0000)!=MatchKind.Same||Age(same,new DateTime(2026,1,1),"0.9.0.0")!=AgeKind.Newer)throw new Exception("date before version");
  if(AutoSelect(MatchKind.Same,AgeKind.Newer,0xFF0000,false,false)||!AutoSelect(MatchKind.Same,AgeKind.Newer,0xFF0000,false,true))throw new Exception("newer is opt-in");
  if(Age(same,d2025,"1.0.0.1")!=AgeKind.Newer||Age(same,d2025,"1.0.0.0")!=AgeKind.Current||Age(same,new DateTime(2024,1,1),"9.0.0.0")!=AgeKind.Older)throw new Exception("age: equal date falls back to version");
  // worse match hidden
  if(Match(same,0xFF2000)!=MatchKind.Worse||Visible(MatchKind.Worse,AgeKind.Newer)||Visible(MatchKind.Same,AgeKind.Current)||!Visible(MatchKind.Same,AgeKind.Newer))throw new Exception("visibility");
  // unsigned installed driver (signature byte set) → signed candidate of equal identifier score is better
  var unsigned=dev(0,0x0DFF0000,"oem3.inf","1.0.0.0",d2025);if(Match(unsigned,0xFF0000)!=MatchKind.Better)throw new Exception("unsigned installed");
  // unknown installed rank: generic Microsoft display driver counts as better, a vendor driver as same
  var basic=new Device{Id="G",Class="Display",Problem=0,InstalledRank=UnknownRank,Inf="display.inf",Provider="Microsoft",HardwareIds=new[]{"PCI\\VEN_1002&DEV_1681"},CompatibleIds=new string[0]};
  if(Match(basic,0xFF0000)!=MatchKind.Missing)throw new Exception("basic display needs driver");
  if(Match(dev(0,UnknownRank,"oem9.inf","1.0",d2025),0xFF0000)!=MatchKind.Same)throw new Exception("unknown rank vendor");
  // DriverRank missing: estimate from MatchingDeviceId (installed via a compatible ID → vendor hardware-ID candidate is better)
  var viaCompat=new Device{Id="Y",Class="Net",Problem=0,InstalledRank=UnknownRank,Inf="oem4.inf",Provider="Vendor",Version="1.0",InstalledDate=d2025,MatchingId="pci\\ven_1&dev_2",HardwareIds=new[]{"PCI\\VEN_1&DEV_2&SUBSYS_3"},CompatibleIds=new[]{"PCI\\VEN_1&DEV_2"}};
  if(EstimatedIdentifierScore(viaCompat)!=0x2000||Match(viaCompat,0xFF0000)!=MatchKind.Better||Match(viaCompat,0xFF2000)!=MatchKind.Same||Match(viaCompat,0xFF3100)!=MatchKind.Worse)throw new Exception("installed rank estimated from MatchingDeviceId");
  // a vendor driver that reports code 43 is listed for reinstall, not auto-selected when only the same driver is available
  var failing=new Device{Id="Z",Class="Net",Problem=43,InstalledRank=0x00FF0000,Inf="oem5.inf",Provider="Realtek",Version="1.0.0.0",InstalledDate=d2025,HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125"},CompatibleIds=new string[0]};
  var fm=Match(failing,0xFF0000);var fa=Age(failing,d2025,"1.0.0.0");
  if(fm!=MatchKind.Same||!Visible(failing,fm,fa)||Visible(same,fm,AgeKind.Current)||AutoSelect(fm,fa,0xFF0000,false,false)||Label(failing,fm,fa,0xFF0000).IndexOf("코드 43",StringComparison.Ordinal)<0)throw new Exception("reinstall listing for a failing vendor driver");
  // device-aware bar: a missing PCI device whose INF lists PCI\VEN&DEV (a compatible ID) is installed automatically; a class-code match is not
  var lan=new Device{Id="L",Class="",Problem=28,InstalledRank=UnknownRank,HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125&SUBSYS_012310EC&REV_05","PCI\\VEN_10EC&DEV_8125&SUBSYS_012310EC"},CompatibleIds=new[]{"PCI\\VEN_10EC&DEV_8125&REV_05","PCI\\VEN_10EC&DEV_8125","PCI\\VEN_10EC&CC_020000","PCI\\CC_020000"}};
  if(!AutoSelect(lan,MatchKind.Missing,AgeKind.Newer,0xFF2001,false,false)||AutoSelect(lan,MatchKind.Missing,AgeKind.Newer,0xFF2003,false,false)||Label(lan,MatchKind.Missing,AgeKind.Newer,0xFF2003).IndexOf("분류 ID",StringComparison.Ordinal)<0||Label(lan,MatchKind.Missing,AgeKind.Newer,0xFF2001).IndexOf("분류",StringComparison.Ordinal)>=0)throw new Exception("device-specific compatible ID is auto-installed, class code is not");
  // newer version of the same maker's driver (v0.35): automatic; another provider, Microsoft's driver, a lower version or an older date stays opt-in
  var gpio=new Device{Id="G2",Class="System",Problem=0,InstalledRank=0x00FF0001,Inf="amdgpio2.inf",Provider="Advanced Micro Devices, Inc",Version="2.2.0.71",InstalledDate=new DateTime(2023,5,1),HardwareIds=new[]{"ACPI\\VEN_AMDI&DEV_0030","ACPI\\AMDI0030"},CompatibleIds=new string[0]};
  var ga=Age(gpio,new DateTime(2026,3,22),"2.2.0.137");
  if(Match(gpio,0xFF0001)!=MatchKind.Same||ga!=AgeKind.Newer||!SameDriverNewer(gpio,"Advanced Micro Devices, Inc.","2.2.0.137",ga)||!AutoSelect(gpio,MatchKind.Same,ga,0xFF0001,false,false,true)||AutoSelect(gpio,MatchKind.Same,ga,0xFF0001,false,false,false))throw new Exception("same maker newer: automatic");
  if(SameDriverNewer(gpio,"Contoso","2.2.0.137",ga)||SameDriverNewer(gpio,"Advanced Micro Devices, Inc.","2.2.0.70",ga)||SameDriverNewer(gpio,"Advanced Micro Devices, Inc.","2.2.0.137",AgeKind.Older)||SameDriverNewer(gpio,"AMD","2.2.0.137",ga))throw new Exception("same maker newer: other provider, lower version or older date is not");
  var inbox=new Device{Id="M",Class="System",Problem=0,InstalledRank=0x00FF0001,Inf="machine.inf",Provider="Microsoft",Version="10.0.26100.1",InstalledDate=d2025,HardwareIds=new[]{"PCI\\VEN_1&DEV_2"},CompatibleIds=new string[0]};
  if(SameDriverNewer(inbox,"Microsoft","10.0.26100.9",AgeKind.Newer)||SameDriverNewer(missing,"Vendor","9.0",AgeKind.Newer))throw new Exception("same maker newer: not for Microsoft's drivers or devices without a driver");
  var usbLan=new Device{Id="U",Class="Net",Problem=0,InstalledRank=0x00FF0001,Inf="oem48.inf",OriginalInf="rtucx22x64.inf",Provider="Realtek",Version="11.19.602.2025",InstalledDate=new DateTime(2016,3,30),HardwareIds=new[]{"USB\\VID_0BDA&PID_8153"},CompatibleIds=new string[0]};
  if(SameDriverNewer(usbLan,"Realtek","1153.22.113.2026","rtu53cx22x64.inf",AgeKind.Newer)||!SameDriverNewer(usbLan,"Realtek","11.20.0.0","rtucx22x64.inf",AgeKind.Newer)||!SameDriverNewer(gpio,"Advanced Micro Devices, Inc.","2.2.0.137","amdgpio2.inf",ga))throw new Exception("same maker newer: the INF name must match when it is known");
  Console.WriteLine("PASS driver status: missing/better/same/worse × newer/current/older, date-before-version, newer opt-in, same maker's newer version automatic, compatible-ID-only manual, unsigned installed, unknown rank, MatchingDeviceId estimate, reinstall listing, device-specific compatible IDs");
 }
}
}
