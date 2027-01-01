// Live Microsoft Update Catalog lookup for any PC — the legal replacement for SDIO's driver packs.
// The catalog lists far more drivers than Windows Update offers automatically (Windows 10 2004+ never auto-delivers "Manual" drivers, and the
// optional list shows only the single best one). The program searches the catalog by the device's own hardware IDs, picks the best entry the
// way Windows ranks drivers, downloads the package from Microsoft's download servers to this PC, checks the published SHA-256 and the signature
// catalogs, and lets Windows (SetupAPI) confirm compatibility before installing. Nothing is redistributed: every file comes from Microsoft to the
// PC that uses it.
//
// How the live catalog behaves (checked against catalog.update.microsoft.com, 2026-10):
//  * search results are sorted newest first, 25 per page; later pages need an ASP.NET postback that the site rejects for scripts, so only page 1
//    is usable. Extra words narrow the search (AND): "<id> Vibranium" returns only packages offered for Windows 10 2004+ — often the generic,
//    non-OEM ones that newer OEM-targeted uploads push off page 1.
//  * a detail page lists the hardware IDs the upload is *targeted* at (often OEM SUBSYS IDs only) and shows at most 300 of them; the INF inside
//    may support more devices (Realtek LAN: 8,288 IDs in the INF, 300 on the page). Small packages of the same chip are therefore opened and
//    their INFs read ("INF probe") before a device is reported as not covered.
//  * the class shown on the page is a display label (Networking, Video, Sound, OtherHardware); the INF class is in the title
//    ("<Provider> <Class> Driver Update (<version>)" or "<Provider> - <Class> - <version>").
//  * the download dialog gives an https URL on catalog.s.download.windowsupdate.com plus the file's SHA-256, which is verified.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SellingPoint {
/// <summary>A catalog candidate for one device, as shown in the result list.</summary>
public sealed class CatalogChoice {
 public Device Device;public CatalogEntry Entry;public List<CatalogEntry> Options=new List<CatalogEntry>();public int Rank=Int32.MaxValue;public bool Selected;
 /// <summary>The rank comes from the package's own INF (downloaded and read), not from the catalog's targeting list.</summary>
 public bool Verified;
 /// <summary>OEM extension packages listed for this exact device; installed after the main driver (Windows Update does the same).</summary>
 public List<CatalogEntry> Extensions=new List<CatalogEntry>();
 public string MatchText{get{string m=Rank<0x1000?"하드웨어 ID 정확히 일치":Rank<0x2000?"하드웨어 ID 일치":DriverCatalog.SpecificMatch(Rank,Device.HardwareIds,Device.CompatibleIds)?"장치 ID 일치":"분류 ID로만 일치 (직접 선택)";return Verified?m+" · INF 확인":m;}}
}
public sealed class CatalogPackResult {public int Devices,Found,Downloaded;public string Folder;public List<string> Missing=new List<string>(),Failed=new List<string>(),Titles=new List<string>();}

public static class CatalogLive {
 // Injectable for tests; defaults talk to www.catalog.update.microsoft.com (pages) and Microsoft's download hosts (files) only.
 public static Func<string,CancellationToken,string> Fetch=FetchHtml;
 public static Action<string,string,long,CancellationToken> Download=DownloadFile;
 public static Action<string,string,string> Extract=ExtractArchive;
 /// <summary>Signature check for every .cat in a downloaded package (the program sets WinVerifyTrust at start-up). Unset = refuse to use packages.</summary>
 public static Action<string> VerifyCatalog;
 /// <summary>Package cache root (the program sets it at start-up). Needed for INF probes during the search.</summary>
 public static string Cache;
 public static int Delay=350,DetailsPerQuery=8,SameContentRows=2,MaxQueries=8,ProbesPerDevice=2;
 public static long MaxBytes=PackageCatalog.MaxPackage,ProbeMaxBytes=64L*1024*1024,ProbeBudget=600L*1024*1024;
 /// <summary>Driver architecture of this Windows (the program only runs on x64).</summary>
 public static string Architecture="AMD64";
 const string Agent=PackageTransfer.Agent+" (personal driver lookup)";
 public const int PageSize=25;

 // ---------- network (rate-limited, cancellable) ----------
 static readonly object Gate=new object();static DateTime last=DateTime.MinValue;
 static void Pace(CancellationToken token){
  lock(Gate){double wait=Delay-(DateTime.UtcNow-last).TotalMilliseconds;if(wait>0&&token.WaitHandle.WaitOne((int)wait))token.ThrowIfCancellationRequested();last=DateTime.UtcNow;}
 }
 static void Backoff(int ms,CancellationToken token){if(token.WaitHandle.WaitOne(ms))token.ThrowIfCancellationRequested();}
 static string FetchHtml(string url,CancellationToken token){
  var uri=new Uri(url);if(uri.Scheme!="https"||!uri.Host.Equals("www.catalog.update.microsoft.com",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("허용되지 않은 카탈로그 주소");
  for(int attempt=1;;attempt++){
   try{Pace(token);ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;var r=(HttpWebRequest)WebRequest.Create(uri);r.UserAgent=Agent;r.Timeout=40000;r.ReadWriteTimeout=40000;r.AllowAutoRedirect=false;
    using(token.Register(()=>r.Abort()))using(var resp=(HttpWebResponse)r.GetResponse()){if(resp.StatusCode!=HttpStatusCode.OK)throw new IOException("HTTP "+(int)resp.StatusCode);using(var s=resp.GetResponseStream())using(var ms=new MemoryStream()){var b=new byte[65536];int n;while((n=s.Read(b,0,b.Length))>0){token.ThrowIfCancellationRequested();ms.Write(b,0,n);if(ms.Length>8*1024*1024)throw new InvalidDataException("카탈로그 페이지가 너무 큼");}return Encoding.UTF8.GetString(ms.ToArray());}}}
   catch(Exception ex){token.ThrowIfCancellationRequested();if(attempt>=3||ex is InvalidDataException)throw;Backoff(2000*attempt,token);}
  }
 }
 static void DownloadFile(string url,string dest,long max,CancellationToken token){
  // Resumes dest+".part" after a dropped connection; the caller checks the published hash of the finished file.
  string part=dest+".part";PackageTransfer.FetchPart(PackageCatalog.OfficialUrl(url),part,-1,max,Agent,60000,token,null);
  if(File.Exists(dest))File.Delete(dest);File.Move(part,dest);
 }
 /// <summary>File names stored in a CAB, validated before anything is expanded (no absolute/parent paths, no multi-volume CABs, size limit).</summary>
 public static List<KeyValuePair<string,long>> CabEntries(string file){
  var list=new List<KeyValuePair<string,long>>();
  using(var stream=File.OpenRead(file))using(var b=new BinaryReader(stream)){
   if(stream.Length<36||Encoding.ASCII.GetString(b.ReadBytes(4))!="MSCF")throw new InvalidDataException("CAB 헤더 오류");
   stream.Position=16;uint offset=b.ReadUInt32();stream.Position=28;int count=b.ReadUInt16();int flags=b.ReadUInt16();
   if((flags&3)!=0||count==0||offset>=stream.Length)throw new InvalidDataException("분할 CAB 또는 빈 CAB");
   stream.Position=offset;long total=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   for(int i=0;i<count;i++){
    uint bytes=b.ReadUInt32();b.ReadUInt32();ushort folder=b.ReadUInt16();b.ReadUInt16();b.ReadUInt16();ushort attributes=b.ReadUInt16();
    if(folder>=0xFFFD)throw new InvalidDataException("분할 CAB 파일");
    var name=new List<byte>();byte v;while((v=b.ReadByte())!=0){name.Add(v);if(name.Count>1024)throw new InvalidDataException("CAB 이름 길이 초과");}
    string key=PackageCatalog.Relative(((attributes&0x80)!=0?Encoding.UTF8:Encoding.GetEncoding(1252)).GetString(name.ToArray()));
    if(!seen.Add(key))throw new InvalidDataException("CAB 파일 이름 중복");total+=bytes;if(bytes>PackageCatalog.MaxFile||total>PackageCatalog.MaxExpanded)throw new InvalidDataException("압축 해제 크기 제한 초과");
    list.Add(new KeyValuePair<string,long>(key,bytes));
   }
  }
  return list;
 }
 static void ExtractArchive(string archive,string format,string dir){
  Directory.CreateDirectory(dir);long total=0;
  if(format=="zip"){using(var z=ZipFile.OpenRead(archive))foreach(var e in z.Entries){if(e.FullName.EndsWith("/"))continue;total+=e.Length;if(total>PackageCatalog.MaxExpanded)throw new InvalidDataException("압축 해제 크기 제한 초과");if(((e.ExternalAttributes>>16)&0xF000)==0xA000)throw new InvalidDataException("ZIP 링크 항목");string path=PackageTransfer.FilePath(dir,PackageCatalog.Relative(e.FullName));Directory.CreateDirectory(Path.GetDirectoryName(path));e.ExtractToFile(path);}return;}
  var entries=CabEntries(archive);
  string expand=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","expand.exe");
  using(var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(expand,"-F:* \""+archive+"\" \""+dir.TrimEnd('\\')+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
   p.OutputDataReceived+=(s,e)=>{};p.ErrorDataReceived+=(s,e)=>{};p.BeginOutputReadLine();p.BeginErrorReadLine();
   if(!p.WaitForExit(15*60*1000)){try{p.Kill();}catch{}throw new IOException("expand.exe 시간 초과");}
   if(p.ExitCode!=0)throw new IOException("expand.exe 실패 ("+p.ExitCode+")");
  }
  // expand.exe keeps the CAB's folder structure (its -I switch is the one that flattens); every stored file must be there with its size, nothing else.
  foreach(var e in entries){string path=PackageTransfer.FilePath(dir,e.Key);if(!File.Exists(path)||new FileInfo(path).Length!=e.Value)throw new InvalidDataException("압축 해제 결과가 CAB 목록과 다릅니다: "+e.Key);}
  if(Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Length!=entries.Count)throw new InvalidDataException("CAB 목록에 없는 파일이 생겼습니다");
 }

 // ---------- session caches ----------
 static readonly Dictionary<string,List<CatalogRow>> Searches=new Dictionary<string,List<CatalogRow>>(StringComparer.OrdinalIgnoreCase);
 static readonly Dictionary<string,CatalogEntry> Details=new Dictionary<string,CatalogEntry>(StringComparer.OrdinalIgnoreCase);
 static readonly Dictionary<string,List<DriverRecord>> Probes=new Dictionary<string,List<DriverRecord>>(StringComparer.OrdinalIgnoreCase);
 static long probed;
 static DateTime cachedSince=DateTime.UtcNow;
 public static void ResetCaches(){lock(Gate){Searches.Clear();Details.Clear();Probes.Clear();probed=0;cachedSince=DateTime.UtcNow;}}
 /// <summary>Forget catalog answers older than <paramref name="age"/>, so "다시 검색" later in the day sees what Microsoft has now (the rounds of one install run still share answers).</summary>
 public static void ExpireCaches(TimeSpan age){bool old;lock(Gate)old=DateTime.UtcNow-cachedSince>age;if(old)ResetCaches();}
 internal static List<CatalogRow> Search(string query,CancellationToken token){
  lock(Gate){List<CatalogRow> hit;if(Searches.TryGetValue(query,out hit))return hit;}
  var rows=CatalogHtml.SearchRows(Fetch(CatalogHtml.SearchUrl(query),token));
  lock(Gate)Searches[query]=rows;return rows;
 }
 internal static CatalogEntry Detail(CatalogRow row,CancellationToken token,Action<string> log){
  lock(Gate){CatalogEntry hit;if(Details.TryGetValue(row.Id,out hit))return hit;}
  CatalogEntry e=null;
  try{e=CatalogHtml.Detail(Fetch(CatalogHtml.DetailUrl(row.Id),token),row.Id,row.Title);if(row.Bytes>0)e.Bytes=row.Bytes;}
  catch(InvalidDataException ex){log("카탈로그 항목 읽기 실패: "+row.Title+" / "+ex.Message);}
  if(e!=null)lock(Gate)Details[row.Id]=e; // a page that could not be read is asked again next time
  return e;
 }

 // ---------- what to search ----------
 static string StripRev(string id){return Regex.Replace(DriverCatalog.Normalize(id),@"&REV_[0-9A-F]+$","");}
 /// <summary>The device's core ID: PCI VEN&DEV, USB VID&PID(&MI), HD Audio function VEN&DEV, HID VID&PID, software component VEN&AID, or the ACPI ID; else the first hardware ID without REV.</summary>
 public static string Core(Device d){
  var ids=(d.HardwareIds??new string[0]).Select(x=>Regex.Replace(DriverCatalog.Normalize(x),@"&REV_[0-9A-F]+","")).Where(x=>x.Length>0).ToList();
  string[] patterns={@"^PCI\\VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}",@"^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}(&MI_[0-9A-F]{2})?",@"^HDAUDIO\\FUNC_[0-9A-F]{2}&VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}",@"^HID\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}",@"^SWC\\VEN_[0-9A-F]{4}&AID_[0-9A-F]{4}",@"^ACPI\\[A-Z0-9_]{3,8}$",@"^ACPI\\VEN_[A-Z0-9]+&DEV_[A-Z0-9]+$"};
  foreach(string p in patterns)foreach(string id in ids){var m=Regex.Match(id,p);if(m.Success)return m.Value;}
  return ids.Count>0?StripRev(ids[0]):null;
 }
 /// <summary>
 /// Search terms, most specific first: an OEM (SUBSYS) hardware ID; for PCI the "VEN&amp;DEV&amp;REV" compatible ID (AMD/ATI publish generic
 /// display drivers that way); the core ID; then the bare and VEN/DEV forms of ACPI IDs (the catalog lists ACPI drivers both ways).
 /// </summary>
 public static List<string> Queries(Device d){
  var list=new List<string>();
  foreach(string h in (d.HardwareIds??new string[0]).Select(StripRev).Where(x=>x.Contains("&SUBSYS_")).Distinct().Take(1))list.Add(h);
  foreach(string c in (d.CompatibleIds??new string[0]).Select(DriverCatalog.Normalize).Where(x=>Regex.IsMatch(x,@"^PCI\\VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}&REV_[0-9A-F]{2}$")).Take(1))list.Add(c);
  string core=Core(d);if(core!=null){list.Add(core);if(core.StartsWith("ACPI\\")&&!core.Contains("&"))list.Add(core.Substring(5));}
  foreach(string h in (d.HardwareIds??new string[0]).Select(DriverCatalog.Normalize).Where(id=>id.StartsWith("ACPI\\")&&id!=core))list.Add(h);
  return list.Where(q=>q.Length>=6).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
 }
 /// <summary>Product words that narrow a full result page to packages for this Windows: "Vibranium" (Windows 10 2004+, also valid on 11), then this Windows 11 version.</summary>
 public static List<string> OsTerms(Version os){
  var list=new List<string>{"Vibranium"};if(os==null||os.Build<22000)return list;
  int b=os.Build;list.Add(b>=28000?"26H1":b>=26200?"25H2":b>=26100?"24H2":b>=22621?"22H2":"21H2");return list;
 }

 // ---------- which catalog entries fit this Windows ----------
 static readonly Dictionary<string,int> Win10=new Dictionary<string,int>{{"1507",10240},{"1511",10586},{"1607",14393},{"1703",15063},{"1709",16299},{"1803",17134},{"1809",17763},{"1903",18362},{"1909",18363},{"2004",19041},{"20H2",19042},{"21H1",19043},{"21H2",19044},{"22H2",19045}};
 static readonly Dictionary<string,int> Win11=new Dictionary<string,int>{{"21H2",22000},{"22H2",22621},{"23H2",22631},{"24H2",26100},{"25H2",26200},{"26H1",28000}};
 static readonly KeyValuePair<string,int>[] Win10Names={new KeyValuePair<string,int>("Fall Creators Update",16299),new KeyValuePair<string,int>("Creators Update",15063),new KeyValuePair<string,int>("Anniversary Update",14393),new KeyValuePair<string,int>("April 2018 Update",17134),new KeyValuePair<string,int>("October 2018 Update",17763),new KeyValuePair<string,int>("May 2019 Update",18362),new KeyValuePair<string,int>("November 2019 Update",18363),new KeyValuePair<string,int>("May 2020 Update",19041)};
 /// <summary>Lowest Windows build a single catalog product name applies to; 0 = not a Windows 10/11 client product (Windows 7/8.1, Server, unknown).</summary>
 public static int ProductBuild(string product){
  string p=Regex.Replace(product??"",@"\s+"," ").Trim();
  if(Regex.IsMatch(p,@"\bServer\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return 0;
  var m=Regex.Match(p,@"^Windows (11|10|- Client)\b(?: Client)?(?: S)?\s*,?\s*(?:version ([0-9]{4}|[0-9]{2}H[12])\b|(Vibranium)\b)?",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  if(!m.Success)return 0;
  string family=m.Groups[1].Value,tag=m.Groups[2].Value.ToUpperInvariant();
  if(m.Groups[3].Success)return 19041;
  if(family=="10"){if(tag.Length>0)return Win10.ContainsKey(tag)?Win10[tag]:Int32.MaxValue;foreach(var n in Win10Names)if(p.IndexOf(n.Key,StringComparison.OrdinalIgnoreCase)>=0)return n.Value;return 10240;}
  if(tag.Length==0)return 22000;return Win11.ContainsKey(tag)?Win11[tag]:Int32.MaxValue;
 }
 /// <summary>
 /// Does the catalog "Products" text cover this Windows build? It lists one or more product names ("Windows 11 Client, version 24H2 and later,
 /// Servicing Drivers, Windows 10, Vibranium and later, ..."); the package fits when any of them applies. Unknown names do not fit
 /// (Windows still re-checks the INF before installing).
 /// </summary>
 public static bool ProductFits(string products,Version os){
  if(String.IsNullOrWhiteSpace(products)||os==null)return false;
  foreach(string p in Regex.Split(products,@",\s*(?=Windows\b)")){int need=ProductBuild(p);if(need>0&&need!=Int32.MaxValue&&os.Build>=need)return true;}
  return false;
 }
 public static bool Firmware(string cls,string title){return String.Equals(cls,"Firmware",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(title??"",@"\b(firmware|bios|uefi)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);}
 static readonly HashSet<string> InfClasses=new HashSet<string>(new[]{"Net","NetClient","NetService","NetTrans","MEDIA","Display","System","Extension","SoftwareComponent","AudioProcessingObject","HIDClass","Bluetooth","SecurityDevices","ComputeAccelerator","Camera","Image","Biometric","USB","USBDevice","SCSIAdapter","HDC","Ports","Sensor","Firmware","Keyboard","Mouse","Monitor","Printer","SmartCardReader","SoftwareDevice","Battery","Processor","SDHost","MTD","WPD","Modem","MultiFunction","DiskDrive","Volume","Infrared","Dot4","Dot4Print","XnaComposite","Media","Biometrics","MediumChanger","Holographic","FloppyDisk","CDROM","TapeDrive","MultiPortSerial","Net Service","Unknown","Other"},StringComparer.OrdinalIgnoreCase);
 /// <summary>
 /// INF class of a catalog entry. Titles carry it ("Realtek Semiconductor Corp. MEDIA Driver Update (6.0.1.1)", "Realtek - Net - 10.75.324.2025");
 /// the page's class field is a display label, mapped where unambiguous (Networking → Net, Video → Display, Sound → MEDIA). "" = unknown.
 /// </summary>
 public static string InfClass(CatalogEntry e){
  string t=e==null?"":(e.Title??"");
  var m=Regex.Match(t,@"\s([A-Za-z0-9]+)\s+Driver Update\s*\(");if(m.Success&&InfClasses.Contains(m.Groups[1].Value))return Canonical(m.Groups[1].Value);
  m=Regex.Match(t,@"\s-\s([A-Za-z0-9]+)\s-\s");if(m.Success&&InfClasses.Contains(m.Groups[1].Value))return Canonical(m.Groups[1].Value);
  string label=e==null?"":(e.Class??"").Trim();
  if(label.Equals("Networking",StringComparison.OrdinalIgnoreCase))return "Net";
  if(label.Equals("Video",StringComparison.OrdinalIgnoreCase))return "Display";
  if(label.Equals("Sound",StringComparison.OrdinalIgnoreCase))return "MEDIA";
  if(InfClasses.Contains(label))return Canonical(label);
  return "";
 }
 static string Canonical(string c){return InfClasses.First(x=>x.Equals(c,StringComparison.OrdinalIgnoreCase));}
 static bool SoftwareComponentDevice(Device d){return (d.HardwareIds??new string[0]).Any(h=>h.StartsWith("SWC\\",StringComparison.OrdinalIgnoreCase));}
 /// <summary>
 /// Can a package of this INF class be the device's own driver? Extension INFs never are; software components and APOs only for the SWC\ devices
 /// that a base driver creates; firmware is never installed by this program.
 /// </summary>
 public static bool MainClassFor(string infClass,Device d){
  if(String.Equals(infClass,"Extension",StringComparison.OrdinalIgnoreCase)||String.Equals(infClass,"Firmware",StringComparison.OrdinalIgnoreCase))return false;
  if(String.Equals(infClass,"SoftwareComponent",StringComparison.OrdinalIgnoreCase)||String.Equals(infClass,"AudioProcessingObject",StringComparison.OrdinalIgnoreCase))return SoftwareComponentDevice(d);
  return true;
 }
 public static bool NetworkPackage(CatalogEntry e){return InstallSafety.NetworkClass(InfClass(e));}
 /// <summary>Windows-style identifier score of a catalog entry for the device from its listed IDs: position of the matching device hardware ID, or 0x2000 + position of a compatible ID.</summary>
 public static int Rank(CatalogEntry e,Device d){
  var listed=new HashSet<string>((e.HardwareIds??new string[0]).Select(DriverCatalog.Normalize),StringComparer.OrdinalIgnoreCase);
  var hw=d.HardwareIds??new string[0];var compat=d.CompatibleIds??new string[0];
  for(int i=0;i<hw.Length;i++)if(listed.Contains(DriverCatalog.Normalize(hw[i])))return i;
  for(int i=0;i<compat.Length;i++)if(listed.Contains(DriverCatalog.Normalize(compat[i])))return 0x2000+i;
  return Int32.MaxValue;
 }
 /// <summary>The entry is for the same chip (an ID that starts with the device's core ID) but not listed for this device's own IDs.</summary>
 public static bool SameChip(CatalogEntry e,string core){
  if(String.IsNullOrEmpty(core)||core.StartsWith("ACPI\\"))return false;
  return (e.HardwareIds??new string[0]).Any(x=>{string n=DriverCatalog.Normalize(x);return n==core||n.StartsWith(core+"&",StringComparison.Ordinal);});
 }
 static bool ArchitectureFits(CatalogEntry e){string a=e.Architecture??"";return a.IndexOf(Architecture,StringComparison.OrdinalIgnoreCase)>=0||(Architecture=="AMD64"&&Regex.IsMatch(a,@"\bx64\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));}
 /// <summary>Entry usable on this PC at all: architecture, Windows build, not firmware.</summary>
 public static bool Fits(CatalogEntry e,Version os){return e!=null&&ArchitectureFits(e)&&ProductFits(e.Products,os)&&!Firmware(e.Class,e.Title)&&!Firmware(InfClass(e),e.Title);}
 /// <summary>Usable main-driver entries for the device, best first: fits this PC, a main-driver class for the device, listed for one of its IDs; then rank, newest date, highest version.</summary>
 public static List<CatalogEntry> Choose(IEnumerable<CatalogEntry> entries,Device d,Version os){
  return entries.Where(e=>Fits(e,os)&&MainClassFor(InfClass(e),d)&&Rank(e,d)!=Int32.MaxValue)
   .GroupBy(e=>e.Id).Select(g=>g.First())
   .OrderBy(e=>Rank(e,d)).ThenByDescending(e=>e.Released).ThenByDescending(e=>e.ParsedVersion).Take(3).ToList();
 }
 /// <summary>Search result rows worth opening, newest first (the site's order): rows that fit this Windows (when the row shows its products), not firmware, not for another architecture.</summary>
 public static List<CatalogRow> Plausible(IEnumerable<CatalogRow> rows,Version os){
  return rows.Where(r=>String.IsNullOrEmpty(r.Products)||ProductFits(r.Products,os))
   .Where(r=>!Regex.IsMatch(r.Classification??"",@"firmware",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)&&!Firmware("",r.Title))
   .Where(r=>Architecture=="AMD64"?!Regex.IsMatch(r.Title??"",@"\bARM64\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant):true)
   .OrderByDescending(r=>r.Updated).ToList();
 }
 static string ContentKey(CatalogRow r){return (r.Title??"")+"|"+(r.Version??"")+"|"+(r.Bytes>0?r.Bytes.ToString():r.Id);}
 static string ContentKey(CatalogEntry e){return (e.Title??"")+"|"+(e.Version??"")+"|"+(e.Bytes>0?e.Bytes.ToString():e.Id);}

 sealed class Hit {public CatalogEntry Entry;public int Rank;public bool Verified;}
 /// <summary>
 /// Look the device up in the catalog. For each search term the newest fitting rows are opened (up to <see cref="DetailsPerQuery"/>, at most
 /// <see cref="SameContentRows"/> uploads of the same package since uploads differ only in targeting). Stops once an entry matches an ID that
 /// names this device model. Without such a match, a full first page is retried with product words, and small packages of the same chip are
 /// opened and their INFs ranked like Windows does. Returns null when nothing fits.
 /// </summary>
 public static CatalogChoice Find(Device d,Version os,CancellationToken token,Action<string> log){
  var hits=new Dictionary<string,Hit>(StringComparer.OrdinalIgnoreCase);var chip=new List<CatalogEntry>();var extensions=new List<CatalogEntry>();
  string core=Core(d);var queries=new Queue<string>(Queries(d));int used=0;bool widened=false;
  Func<bool> good=()=>hits.Values.Any(h=>DriverCatalog.SpecificMatch(h.Rank,d.HardwareIds,d.CompatibleIds));
  while(queries.Count>0&&used<MaxQueries){
   token.ThrowIfCancellationRequested();string q=queries.Dequeue();used++;
   List<CatalogRow> rows=Search(q,token);int opened=0;var perContent=new Dictionary<string,int>();
   foreach(var r in Plausible(rows,os)){
    if(opened>=DetailsPerQuery)break;string key=ContentKey(r);int n;perContent.TryGetValue(key,out n);if(n>=SameContentRows)continue;
    perContent[key]=n+1;opened++;var e=Detail(r,token,log);if(e==null||!Fits(e,os))continue;
    string cls=InfClass(e);int rank=Rank(e,d);
    if(String.Equals(cls,"Extension",StringComparison.OrdinalIgnoreCase)){if(rank<0x1000)extensions.Add(e);continue;}
    if(!MainClassFor(cls,d))continue;
    if(rank!=Int32.MaxValue){if(!hits.ContainsKey(e.Id))hits[e.Id]=new Hit{Entry=e,Rank=rank};perContent[key]=SameContentRows;}
    else if(SameChip(e,core)||(e.Truncated&&core!=null&&!core.StartsWith("ACPI\\")))chip.Add(e);
   }
   if(good())break;
   // A full page means older (often generic, non-OEM) uploads were pushed off it: narrow the same ID with product words, once.
   if(!widened&&core!=null&&q.Equals(core,StringComparison.OrdinalIgnoreCase)&&rows.Count>=PageSize){widened=true;foreach(string t in OsTerms(os))queries.Enqueue(core+" "+t);}
  }
  if(!good())ProbeChip(d,os,core,chip,hits,token,log);
  if(hits.Count==0)return null;
  var ordered=hits.Values.OrderBy(h=>h.Rank).ThenByDescending(h=>h.Entry.Released).ThenByDescending(h=>h.Entry.ParsedVersion).Take(3).ToList();
  var choice=new CatalogChoice{Device=d,Entry=ordered[0].Entry,Options=ordered.Select(h=>h.Entry).ToList(),Rank=ordered[0].Rank,Verified=ordered[0].Verified};
  choice.Extensions=extensions.Where(x=>x.Bytes<=ProbeMaxBytes).GroupBy(x=>x.Id).Select(g=>g.First()).OrderBy(x=>Rank(x,d)).ThenByDescending(x=>x.Released).Take(1).ToList();
  choice.Selected=AutoSelect(d,choice,ordered.Select(h=>new KeyValuePair<CatalogEntry,int>(h.Entry,h.Rank)).ToList());
  return choice;
 }
 /// <summary>Compatibility wrapper: the entries of <see cref="Find"/>, best first (empty when nothing fits).</summary>
 public static List<CatalogEntry> Lookup(Device d,Version os,CancellationToken token,Action<string> log){var c=Find(d,os,token,log);return c==null?new List<CatalogEntry>():c.Options;}
 /// <summary>
 /// INF probe: the catalog lists this chip only for other PCs' IDs (or its ID list is cut off). Small packages are downloaded once (they are needed
 /// for the installation anyway), verified, and their INFs ranked against the device the way Windows does.
 /// </summary>
 static void ProbeChip(Device d,Version os,string core,List<CatalogEntry> chip,Dictionary<string,Hit> hits,CancellationToken token,Action<string> log){
  if(Cache==null||VerifyCatalog==null||chip.Count==0)return;
  int tried=0;
  foreach(var e in chip.Where(x=>x.Bytes>0&&x.Bytes<=ProbeMaxBytes).GroupBy(ContentKey).Select(g=>g.First()).OrderByDescending(x=>x.Released).ThenByDescending(x=>x.ParsedVersion)){
   if(tried>=ProbesPerDevice)break;
   List<DriverRecord> infs;
   lock(Gate){if(!Probes.TryGetValue(e.Id,out infs)){if(probed+e.Bytes>ProbeBudget)return;probed+=e.Bytes;}}
   tried++;
   if(infs==null){
    try{string dir=Acquire(e,Cache,token,log);infs=DriverCatalog.Build(dir,token,log).Drivers;}
    catch(OperationCanceledException){throw;}catch(Exception ex){log("카탈로그 패키지 확인 실패: "+e.Title+" / "+ex.Message);infs=new List<DriverRecord>();}
    lock(Gate)Probes[e.Id]=infs;
   }
   int rank=infs.Where(r=>MainClassFor(r.Class,d)).SelectMany(r=>r.Models).Select(m=>DriverCatalog.Score(m,d.HardwareIds,d.CompatibleIds,os)).DefaultIfEmpty(Int32.MaxValue).Min();
   if(rank==Int32.MaxValue)continue;
   int id=DriverCatalog.IdentifierScore(rank);if(!hits.ContainsKey(e.Id))hits[e.Id]=new Hit{Entry=e,Rank=id,Verified=true};
   log("카탈로그 패키지 INF에서 장치 확인: "+e.Title);
   if(DriverCatalog.SpecificMatch(id,d.HardwareIds,d.CompatibleIds))return;
  }
 }
 /// <summary>Auto-select only when the device needs a driver (or runs a generic one), the best entry names this device model, and no equally good alternative from another provider competes.</summary>
 static bool AutoSelect(Device d,CatalogChoice c,List<KeyValuePair<CatalogEntry,int>> ranked){
  if(!(TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d))||!DriverCatalog.SpecificMatch(c.Rank,d.HardwareIds,d.CompatibleIds))return false;
  return !ranked.Skip(1).Any(o=>o.Value==c.Rank&&o.Key.Released==c.Entry.Released&&!String.Equals(o.Key.Provider,c.Entry.Provider,StringComparison.OrdinalIgnoreCase));
 }
 public static bool AutoSelect(Device d,List<CatalogEntry> options){
  if(options==null||options.Count==0)return false;var c=new CatalogChoice{Device=d,Entry=options[0],Rank=Rank(options[0],d)};
  return AutoSelect(d,c,options.Select(o=>new KeyValuePair<CatalogEntry,int>(o,Rank(o,d))).ToList());
 }
 public static CatalogChoice ChoiceFor(Device d,List<CatalogEntry> options){var e=options[0];var c=new CatalogChoice{Device=d,Entry=e,Options=options,Rank=Rank(e,d)};c.Selected=AutoSelect(d,options);return c;}

 /// <summary>
 /// Download the entry's package from Microsoft to the local cache, check the published SHA-256, unpack it (validated names, temp folder, then
 /// renamed) and verify every signature catalog. Returns the unpacked folder.
 /// </summary>
 public static string Acquire(CatalogEntry e,string cache,CancellationToken token,Action<string> log){
  if(!Regex.IsMatch(e.Id??"",@"^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$"))throw new InvalidDataException("잘못된 카탈로그 항목");
  if(VerifyCatalog==null)throw new InvalidOperationException("서명 확인기가 설정되지 않았습니다");
  string dir=Path.Combine(cache,"catalog-x",e.Id);
  if(Directory.Exists(dir)&&File.Exists(Path.Combine(dir,".complete"))){
   try{foreach(string c in DriverCatalog.FilesOf(dir,".cat",SearchOption.AllDirectories))VerifyCatalog(c);log("이전에 받은 패키지 사용: "+e.Title);return dir;}
   catch(Exception ex){log("이전에 받은 패키지를 다시 받습니다: "+ex.Message);TryDelete(dir);}
  }else if(Directory.Exists(dir))TryDelete(dir);
  var info=CatalogHtml.Download(Fetch(CatalogHtml.DownloadDialogUrl(e.Id),token));string url=info.Url;
  if(url.StartsWith("http://",StringComparison.OrdinalIgnoreCase))url="https://"+url.Substring(7); // older entries still hand out http:// links; the same hosts serve https
  var uri=PackageCatalog.OfficialUrl(url);
  string format=uri.AbsolutePath.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)?"zip":uri.AbsolutePath.EndsWith(".cab",StringComparison.OrdinalIgnoreCase)?"cab":null;if(format==null)throw new InvalidDataException("CAB/ZIP이 아닌 패키지");
  string archives=Path.Combine(cache,"catalog");Directory.CreateDirectory(archives);string archive=Path.Combine(archives,e.Id+"."+format);
  token.ThrowIfCancellationRequested();
  if(File.Exists(archive)&&!HashMatches(archive,info)){log("받아 둔 파일이 손상되어 다시 받습니다: "+e.Title);File.Delete(archive);}
  if(!File.Exists(archive)){log("Microsoft 서버에서 받는 중: "+e.Title);Download(uri.AbsoluteUri,archive,MaxBytes,token);
   if(!HashMatches(archive,info)){TryDeleteFile(archive);throw new InvalidDataException("받은 파일의 해시(SHA-256/SHA-1)가 Microsoft 카탈로그에 공개된 값과 다릅니다: "+e.Title);}}
  else log("이전에 받은 파일 사용: "+e.Title);
  token.ThrowIfCancellationRequested();
  string tmp=dir+".tmp-"+Guid.NewGuid().ToString("N").Substring(0,8);
  try{
   Extract(archive,format,tmp);
   var cats=DriverCatalog.FilesOf(tmp,".cat",SearchOption.AllDirectories);
   if(cats.Length==0)throw new InvalidDataException("서명 카탈로그(.cat)가 없는 패키지: "+e.Title);
   try{foreach(string c in cats){token.ThrowIfCancellationRequested();VerifyCatalog(c);}}catch(OperationCanceledException){throw;}catch{TryDeleteFile(archive);throw;}
   if(DriverCatalog.FilesOf(tmp,".inf",SearchOption.AllDirectories).Length==0)throw new InvalidDataException("INF가 없는 패키지: "+e.Title);
   File.WriteAllText(Path.Combine(tmp,".complete"),e.Title??"");
   Directory.Move(tmp,dir);
  }finally{if(Directory.Exists(tmp))TryDelete(tmp);}
  return dir;
 }
 static bool HashMatches(string file,CatalogDownload info){
  if(info.Sha256!=null)return DriverCatalog.Fingerprint(file)==info.Sha256;
  if(info.Sha1!=null){using(var s=File.OpenRead(file))using(var h=System.Security.Cryptography.SHA1.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","").ToLowerInvariant()==info.Sha1;}
  return true; // no published hash: the signature catalogs and Windows' own driver signature check still apply
 }
 static void TryDelete(string dir){try{if(Directory.Exists(dir))Directory.Delete(dir,true);}catch{}}
 static void TryDeleteFile(string f){try{if(File.Exists(f))File.Delete(f);}catch{}}
 /// <summary>INFs of the same package that only add features to the main driver (extension INFs / software components); installed together with it, as Windows Update does.</summary>
 public static List<string> CompanionInfs(string dir,string mainInf){
  var list=new List<string>();
  foreach(string f in DriverCatalog.FilesOf(dir,".inf",SearchOption.AllDirectories)){
   if(String.Equals(Path.GetFullPath(f),Path.GetFullPath(mainInf??""),StringComparison.OrdinalIgnoreCase))continue;
   try{var rec=DriverCatalog.Parse(File.ReadAllText(f),Path.GetFileName(f),"");if(String.Equals(rec.Class,"Extension",StringComparison.OrdinalIgnoreCase)||String.Equals(rec.Class,"SoftwareComponent",StringComparison.OrdinalIgnoreCase))list.Add(f);}catch(FormatException){}
  }
  return list;
 }
 /// <summary>Keep the package cache bounded: drop downloads and unpacked folders older than <paramref name="days"/>, then the oldest until under <paramref name="maxBytes"/>.</summary>
 public static void PruneCache(string cache,int days,long maxBytes,Action<string> log){
  try{
   string archives=Path.Combine(cache,"catalog"),unpacked=Path.Combine(cache,"catalog-x");
   var items=new List<KeyValuePair<FileSystemInfo,long>>();
   if(Directory.Exists(archives))foreach(var f in new DirectoryInfo(archives).GetFiles())items.Add(new KeyValuePair<FileSystemInfo,long>(f,f.Length));
   if(Directory.Exists(unpacked))foreach(var d in new DirectoryInfo(unpacked).GetDirectories()){long size=0;try{size=d.GetFiles("*",SearchOption.AllDirectories).Sum(x=>x.Length);}catch{}items.Add(new KeyValuePair<FileSystemInfo,long>(d,size));}
   // DB packages and unfinished downloads in the cache root (up to 800 MB each) age out the same way.
   if(Directory.Exists(cache))foreach(var f in new DirectoryInfo(cache).GetFiles().Where(f=>Regex.IsMatch(f.Name,@"\.(cab|zip|part)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)))items.Add(new KeyValuePair<FileSystemInfo,long>(f,f.Length));
   // Left behind by a crash or power loss during an earlier install (normally deleted right after use); a running install's folders are newer than this.
   DateTime stale=DateTime.Now.AddHours(-2);var orphans=new List<DirectoryInfo>();
   if(Directory.Exists(cache))orphans.AddRange(new DirectoryInfo(cache).GetDirectories().Where(d=>Regex.IsMatch(d.Name,@"^([0-9a-f]{64}-[0-9a-f]{32}|x-[0-9a-f]{12}-[0-9a-f]{8})$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)));
   if(Directory.Exists(Path.Combine(cache,"usb-staging")))orphans.AddRange(new DirectoryInfo(Path.Combine(cache,"usb-staging")).GetDirectories());
   if(Directory.Exists(unpacked))orphans.AddRange(new DirectoryInfo(unpacked).GetDirectories().Where(d=>d.Name.Contains(".tmp-")));
   foreach(var d in orphans.Where(d=>d.LastWriteTime<stale)){try{d.Delete(true);log("남아 있던 임시 폴더 정리: "+d.Name);}catch{}}
   items.RemoveAll(x=>{x.Key.Refresh();return !x.Key.Exists;});
   long total=items.Sum(x=>x.Value);DateTime cut=DateTime.Now.AddDays(-days);
   foreach(var it in items.OrderBy(x=>x.Key.LastWriteTime)){
    if(it.Key.LastWriteTime>=cut&&total<=maxBytes)continue;
    try{if(it.Key is DirectoryInfo)((DirectoryInfo)it.Key).Delete(true);else it.Key.Delete();total-=it.Value;}catch{}
   }
  }catch(Exception ex){log("드라이버 임시 파일 정리 실패: "+ex.Message);}
 }

 // ---------- devices of another PC (the legal version of SDIO's snapshot + driver packs) ----------
 /// <summary>Read the device list saved on another PC ("이 PC 장치 목록 저장" ZIP, or the devices.json inside it).</summary>
 public static DiagnosticReport LoadDeviceList(string path){
  byte[] bytes;
  if(Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase)){using(var zip=ZipFile.OpenRead(path)){var entries=zip.Entries.Where(e=>e.FullName=="devices.json").ToArray();if(entries.Length!=1||entries[0].Length>4*1024*1024)throw new InvalidDataException("장치 목록 ZIP이 아닙니다 (devices.json 없음)");using(var s=entries[0].Open())using(var ms=new MemoryStream()){var buffer=new byte[65536];int n;while((n=s.Read(buffer,0,buffer.Length))>0){ms.Write(buffer,0,n);if(ms.Length>4*1024*1024)throw new InvalidDataException("장치 목록이 너무 큽니다");}bytes=ms.ToArray();}}}
  else bytes=PackageFeed.ReadFile(path,4*1024*1024);
  var report=PackageFeed.Read<DiagnosticReport>(bytes);if(report==null||report.Devices==null||report.Devices.Count==0)throw new InvalidDataException("장치 목록이 비어 있습니다");
  if(report.Devices.Count>4096||report.Devices.Any(d=>d!=null&&((d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0])).Concat(new[]{d.MatchingId??"",d.OriginalInf??""}).Any(i=>i==null||i.Length>1024)))throw new InvalidDataException("장치 목록 형식이 올바르지 않습니다");
  return report;
 }
 public static Version ReportWindows(DiagnosticReport r){Version v;return Version.TryParse(r.WindowsVersion??"",out v)?v:new Version(10,0,19045);}
 public static List<Device> ReportDevices(DiagnosticReport r){
  Func<string,DateTime> date=s=>{DateTime t;return DateTime.TryParseExact(s??"","yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out t)?t:DateTime.MinValue;};
  return r.Devices.Where(x=>x!=null&&x.HardwareIds!=null&&x.HardwareIds.Length>0).Select(x=>new Device{Id="LIST\\"+x.Number,Name="",Class=x.Class??"",Problem=x.ProblemCode,Inf=x.DriverInf??"",Provider=x.DriverProvider??"",Version=x.DriverVersion??"",HardwareIds=x.HardwareIds,CompatibleIds=x.CompatibleIds??new string[0],InstalledDate=date(x.DriverDate),OriginalInf=x.OriginalInf,MatchingId=x.MatchingId,InstalledRank=x.DriverRank??-1}).ToList();
 }
 static string Safe(string s,int max){string t=new string((s??"").Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();if(t.Length==0)t="PC";return t.Length>max?t.Substring(0,max).Trim():t;}
 /// <summary>
 /// Build a driver folder for another PC from its device list: every device that needs a driver is looked up in the catalog and its package is
 /// downloaded from Microsoft and unpacked under &lt;output&gt;\SellingPoint-Drivers-&lt;name&gt;-&lt;date&gt;\Drivers. The program on that PC finds the
 /// "Drivers" folder on the USB drive by itself. The folder is for that owner's own PC (README says so).
 /// </summary>
 public static CatalogPackResult BuildPack(DiagnosticReport report,string label,string outputRoot,string cache,CancellationToken token,Action<string> log,Action<string> phase){
  string root=Path.Combine(outputRoot,"SellingPoint-Drivers-"+Safe(label,40)+"-"+DateTime.Now.ToString("yyyyMMdd-HHmm"));
  var result=BuildPackInto(report,Path.Combine(root,"Drivers"),cache,token,log,phase);result.Folder=root;
  File.WriteAllText(Path.Combine(root,"README-KO.txt"),
   "셀링포인트 드라이버 도우미 · "+label+" 전용 드라이버 폴더\r\n\r\n"+
   "이 폴더의 드라이버는 Microsoft Update Catalog(Microsoft 공식 서버)에서 이 PC의 장치 목록에 맞춰 받은 것입니다.\r\n"+
   "사용법: 이 USB를 해당 PC에 꽂고 셀링포인트 드라이버 도우미를 실행하면 Drivers 폴더를 자동으로 찾아 Windows 호환성 검사 후 설치합니다.\r\n\r\n"+
   "주의: 각 드라이버의 저작권은 제조사에 있습니다. 본인 PC 복구용으로만 쓰고, 다른 사람에게 배포하거나 인터넷에 올리지 마세요.\r\n\r\n"+
   "받은 드라이버\r\n"+String.Join("\r\n",result.Titles.Select(x=>"  · "+x))+"\r\n"+
   (result.Missing.Count>0?"\r\n카탈로그에 없는 장치 (제조사 홈페이지에서 받아 Drivers 폴더에 넣으세요)\r\n"+String.Join("\r\n",result.Missing)+"\r\n":""),new UTF8Encoding(true));
  return result;
 }
 /// <summary>
 /// Look up every device of the list that needs a driver, download the first catalog option that verifies (hash + signature) and unpack it
 /// into <paramref name="drivers"/>\NN-title (extensions too). Used for another PC's device list.
 /// </summary>
 public static CatalogPackResult BuildPackInto(DiagnosticReport report,string drivers,string cache,CancellationToken token,Action<string> log,Action<string> phase){
  var os=ReportWindows(report);var devices=ReportDevices(report).Where(d=>TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d)).ToList();
  Directory.CreateDirectory(drivers);
  var result=new CatalogPackResult{Devices=devices.Count,Folder=drivers};int n=Directory.GetDirectories(drivers).Length;var done=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  string oldCache=Cache;if(Cache==null)Cache=cache;
  try{
   int i=0;
   foreach(var d in devices){
    token.ThrowIfCancellationRequested();string name=TierSearch.FriendlyName(d);phase("카탈로그 검색 "+(++i)+"/"+devices.Count+" · "+name);
    CatalogChoice found;try{found=Find(d,os,token,log);}catch(OperationCanceledException){throw;}catch(Exception ex){log("검색 실패: "+name+" / "+ex.Message);result.Failed.Add(name);continue;}
    if(found==null){result.Missing.Add(name+" ("+(Core(d)??"")+")");continue;}result.Found++;
    Func<CatalogEntry,bool> take=e=>{
     if(done.Contains(e.Id))return true;
     try{phase("Microsoft에서 받는 중 · "+e.Title);string dir=Acquire(e,cache,token,log);string dest=Path.Combine(drivers,(++n).ToString("00")+"-"+Safe(e.Title,32));CopyTree(dir,dest);done.Add(e.Id);result.Downloaded++;
      result.Titles.Add(e.Title+" "+e.Version+" ("+name+")");return true;}
     catch(OperationCanceledException){throw;}catch(Exception ex){log("받기 실패: "+e.Title+" / "+ex.Message);return false;}
    };
    bool ok=found.Options.Any(take); // first option that downloads and verifies
    if(ok)foreach(var x in found.Extensions)take(x);
    else result.Failed.Add(name);
   }
  }finally{Cache=oldCache;}
  return result;
 }
 static void CopyTree(string source,string dest){
  Directory.CreateDirectory(dest);
  foreach(string f in Directory.GetFiles(source))if(!Path.GetFileName(f).Equals(".complete",StringComparison.OrdinalIgnoreCase))File.Copy(f,Path.Combine(dest,Path.GetFileName(f)),true);
  foreach(string d in Directory.GetDirectories(source))if((File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)CopyTree(d,Path.Combine(dest,Path.GetFileName(d)));
 }
}
}
