// "USB에 드라이버 담기": driver folders the person makes on a PC with internet, for a PC without internet. Every file comes from Microsoft's
// servers (packages of the signed DB, pinned by SHA-256; catalog packages checked against the hash Microsoft publishes) or from the person's
// own PC (pnputil export). Nothing is redistributed by SellingPoint; the README in each folder says it is for the owner's own PC.
//
// Layout on the drive:
//   <drive>\SellingPoint-USB-Drivers\README-KO.txt
//   <drive>\SellingPoint-USB-Drivers\PC-requests\<PC>-<time>.zip        device list saved by a PC without internet ("요청")
//   <drive>\SellingPoint-USB-Drivers\<label>-<time>\sellingpoint-pack.json
//                                                  \offline-pack\<sha256>.cab|zip   DB packages (found by hash)
//                                                  \Drivers\NN-<title>\…            unpacked catalog packages (Windows ranks them)
//                                                  \backup\…                        pnputil export of the PC itself (format prep)
//   <drive>\SellingPoint-DriverHelper\                                           copy of the program when it ran from another drive
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

namespace SellingPoint {
[DataContract] public sealed class PackManifest {
 [DataMember] public int Schema=1;
 /// <summary>model / network / request / thispc</summary>
 [DataMember] public string Kind,Label,CreatedUtc,AppVersion,Windows;
 [DataMember] public List<string> Contents=new List<string>();
 [DataMember] public List<string> Missing=new List<string>();
 [DataMember] public long Bytes;
 /// <summary>Some packages could not be fetched (connection, full stick); building the same pack again continues in this folder.</summary>
 [DataMember] public bool Incomplete;
}
[DataContract] public sealed class TargetDeviceEntry {[DataMember] public string Core,Class,Label;[DataMember] public string[] HardwareIds,CompatibleIds;}
[DataContract] public sealed class TargetModelEntry {[DataMember] public string Model;/* the firmware of this model has no name: recognised by its chips only */[DataMember] public bool Unnamed;/* part of the CPU name when another model has the same board and chips ("5625U") */[DataMember] public string Processor;[DataMember] public List<TargetDeviceEntry> Devices;}
[DataContract] public sealed class TargetList {[DataMember] public int Schema;[DataMember] public List<TargetModelEntry> Models;[DataMember] public List<TargetDeviceEntry> Devices;}
public sealed class UsbRequest {public string File;public DiagnosticReport Report;public string Label;public DateTime Saved;public int Needed;}
public sealed class PackResult {public string Folder;public int Packages,Folders;public long Bytes;public List<string> Missing=new List<string>(),Failed=new List<string>();public string ProgramCopy;}
public sealed class UsbDrive {public string Root,Label;public long Free,Total;public bool Removable,System;public override string ToString(){return Label;}}

public static class UsbPacks {
 public const string Folder="SellingPoint-USB-Drivers",Requests="PC-requests",ManifestName="sellingpoint-pack.json",ProgramFolder="SellingPoint-DriverHelper";
 public static readonly Version Win11=new Version(10,0,26100),Win10=new Version(10,0,19045);
 public static string Root(string drive){return Path.Combine(drive,Folder);}
 static string Safe(string s,int max){string t=new string((s??"").Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();if(t.Length==0)t="PC";return t.Length>max?t.Substring(0,max).Trim():t;}
 public static string Stamp(){return DateTime.Now.ToString("yyyyMMdd-HHmm");}

 // ---------- drives ----------
 internal static Func<List<UsbDrive>> DriveProbe=ProbeDrives;
 static List<UsbDrive> ProbeDrives(){
  var list=new List<UsbDrive>();string system=Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))??"";
  foreach(var d in DriveInfo.GetDrives()){
   try{if(!d.IsReady||(d.DriveType!=DriveType.Removable&&d.DriveType!=DriveType.Fixed))continue;
    bool sys=String.Equals(d.Name,system,StringComparison.OrdinalIgnoreCase);string name=String.IsNullOrWhiteSpace(d.VolumeLabel)?(d.DriveType==DriveType.Removable?"USB":"디스크"):d.VolumeLabel;
    list.Add(new UsbDrive{Root=d.RootDirectory.FullName,Removable=d.DriveType==DriveType.Removable,System=sys,Free=d.AvailableFreeSpace,Total=d.TotalSize,Label=d.Name.TrimEnd('\\')+" "+name+" · 여유 "+Size(d.AvailableFreeSpace)+(sys?" (Windows 드라이브)":"")});
   }catch{}
  }
  return list;
 }
 public static List<UsbDrive> Drives(){try{return DriveProbe();}catch{return new List<UsbDrive>();}}
 /// <summary>Best place for driver folders: the drive the program runs from when it is not the Windows drive, else the first removable drive, else another non-Windows drive.</summary>
 public static UsbDrive DefaultDrive(string app){
  var drives=Drives().Where(d=>!d.System).ToList();string root=Path.GetPathRoot(app??"")??"";
  return drives.FirstOrDefault(d=>String.Equals(d.Root,root,StringComparison.OrdinalIgnoreCase))??drives.FirstOrDefault(d=>d.Removable)??drives.FirstOrDefault();
 }
 /// <summary>Where a device list goes without asking: the drive the program runs from (when it is not the Windows drive), else a removable drive. Null = ask the person.</summary>
 public static UsbDrive RequestDrive(string app){
  var drives=Drives().Where(d=>!d.System).ToList();string root=Path.GetPathRoot(app??"")??"";
  return drives.FirstOrDefault(d=>String.Equals(d.Root,root,StringComparison.OrdinalIgnoreCase))??drives.FirstOrDefault(d=>d.Removable);
 }
 public static string Size(long bytes){return bytes>=1L<<30?(bytes/1073741824.0).ToString("F1")+"GB":Math.Max(1,bytes>>20)+"MB";}

 // ---------- requests from PCs without internet ----------
 /// <summary>Save this PC's device list on the drive so a PC with internet can fetch exactly its drivers. Overwrites today's earlier request of the same PC.
 /// PCs without a model name are all called "PC": with <paramref name="own"/> (is this file from this PC?) another PC's list of the same day is kept.</summary>
 public static string SaveRequest(DiagnosticReport report,string drive,Func<string,bool> own=null){
  string dir=Path.Combine(Root(drive),Requests);Directory.CreateDirectory(dir);WriteRootReadme(drive);
  string label=Label(report);string path=Path.Combine(dir,Safe(label,40)+"-"+DateTime.Now.ToString("yyyyMMdd")+".zip");
  if(own!=null&&File.Exists(path)&&!own(path))path=Path.Combine(dir,Safe(label,40)+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip");
  Diagnostics.Save(path,report,null);return path;
 }
 public static string Label(DiagnosticReport r){
  if(r==null)return "PC";if(!String.IsNullOrWhiteSpace(r.RegisteredModel))return r.RegisteredModel;
  string m=(r.Model??"").Trim(),maker=(r.Manufacturer??"").Trim();if(m.Length==0||m=="확인 불가"){string cpu=Diagnostics.ShortProcessor(r.Processor);return (maker.Length>0?maker+" PC":"PC")+(cpu.Length>0?" ("+cpu+")":"");}
  return maker.Length>0&&m.IndexOf(maker,StringComparison.OrdinalIgnoreCase)<0&&maker.Length<=16?maker+" "+m:m;
 }
 /// <summary>Open requests on the given drive roots (a request is closed when its pack was made: the file then moves into the pack).</summary>
 public static List<UsbRequest> FindRequests(IEnumerable<string> roots){
  var list=new List<UsbRequest>();
  foreach(string root in roots.Distinct(StringComparer.OrdinalIgnoreCase)){
   string dir=Path.Combine(root,Folder,Requests);if(!Directory.Exists(dir))continue;
   string[] files;try{files=Directory.GetFiles(dir,"*.zip");}catch{continue;}
   foreach(string f in files){try{var r=CatalogLive.LoadDeviceList(f);int need=CatalogLive.ReportDevices(r).Count(d=>TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d));list.Add(new UsbRequest{File=f,Report=r,Label=Label(r),Saved=File.GetLastWriteTime(f),Needed=need});}catch{}}
  }
  return list.OrderByDescending(x=>x.Saved).ToList();
 }

 // ---------- which DB packages ----------
 /// <summary>For each device and each Windows version: the best DB package (Windows rank, then newest date/version). Union by file.</summary>
 public static List<DriverPackage> PackagesFor(PackageCatalog db,IEnumerable<Device> devices,IEnumerable<Version> oses){
  var chosen=new Dictionary<string,DriverPackage>(StringComparer.OrdinalIgnoreCase);
  foreach(var d in devices)foreach(var os in oses){
   bool vendor=TierSearch.PreferVendor(d)||d.Problem==28;
   var best=PackageSelection.Distinct(db.Find(d.HardwareIds??new string[0],d.CompatibleIds??new string[0],os,"",true).Where(m=>!vendor||TierSearch.VendorPackage(m.Driver))).FirstOrDefault(m=>DriverCatalog.SpecificMatch(m.Rank,d.HardwareIds,d.CompatibleIds));
   if(best!=null)chosen[best.Package.Sha256]=best.Package;
  }
  return chosen.Values.OrderBy(p=>p.Title).ToList();
 }
 /// <summary>How well a DB package covers a chip on one Windows version: INF IDs of the chip (any maker's board) in sections for that Windows.</summary>
 public sealed class ChipFit {
  public DriverPackage Package;public HashSet<string> Ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);public bool Bare;public DateTime Date=DateTime.MinValue;public Version Version=new Version(0,0);
  public static ChipFit Of(DriverPackage p,string core,string cls,Version os){
   var f=new ChipFit{Package=p};
   foreach(var d in p.Drivers){
    if(!PackageCatalog.InstallableClass(d.Class)||(!String.IsNullOrEmpty(cls)&&!String.Equals(d.Class,cls,StringComparison.OrdinalIgnoreCase)))continue;
    foreach(var m in d.Models)foreach(string raw in m.Ids??new string[0]){
     string id=DriverCatalog.Normalize(raw);if(id!=core&&!id.StartsWith(core+"&",StringComparison.Ordinal))continue;
     if(DriverCatalog.Score(m,new[]{id},new string[0],os)==Int32.MaxValue)continue;
     f.Ids.Add(id);if(id==core)f.Bare=true;
     DateTime date=DriverCatalog.ParseDate(d.DriverDate);Version v=PackageSelection.VersionOf(d.DriverVersion);if(date>f.Date||(date==f.Date&&v>f.Version)){f.Date=date;f.Version=v;}
    }
   }
   return f.Ids.Count>0?f:null;
  }
 }
 public const int MaxPackagesPerChip=4;
 /// <summary>
 /// Pack for a PC that is not known yet ("인터넷 연결용 드라이버 모음"). The board's exact IDs are unknown here, so for each chip (PCI VEN&amp;DEV,
 /// USB VID&amp;PID[&amp;MI]) and each Windows version: the newest DB package whose INF names the chip; then, unless that INF already lists the chip ID
 /// alone (fits any board), the package listing it alone, else the packages adding the most boards (maker subsystem IDs) not yet covered, up to
 /// <see cref="MaxPackagesPerChip"/>. On that PC Windows picks the matching INF entry.
 /// </summary>
 public static List<DriverPackage> PackagesForChips(PackageCatalog db,IEnumerable<TargetDeviceEntry> chips,IEnumerable<Version> oses){
  var chosen=new Dictionary<string,DriverPackage>(StringComparer.OrdinalIgnoreCase);
  foreach(var chip in chips){string core=DriverCatalog.Normalize(chip.Core);if(core.Length==0)continue;
   foreach(var os in oses){
    var named=db.PackagesNaming(core);var fits=db.Packages.Where(named.Contains).Select(p=>ChipFit.Of(p,core,chip.Class,os)).Where(f=>f!=null).ToList();if(fits.Count==0)continue;
    foreach(var f in Cover(fits))chosen[f.Package.Sha256]=f.Package;
   }
  }
  return chosen.Values.OrderBy(p=>p.Title).ToList();
 }
 /// <summary>Newest first; then the any-board package, or greedily the ones adding the most not yet covered IDs.</summary>
 public static List<ChipFit> Cover(List<ChipFit> fits){
  var newest=fits.OrderByDescending(f=>f.Date).ThenByDescending(f=>f.Version).ThenBy(f=>f.Package.Bytes).First();
  var list=new List<ChipFit>{newest};if(newest.Bare)return list;
  var bare=fits.Where(f=>f.Bare).OrderByDescending(f=>f.Date).ThenByDescending(f=>f.Version).ThenBy(f=>f.Package.Bytes).FirstOrDefault();
  if(bare!=null){list.Add(bare);return list;}
  var covered=new HashSet<string>(newest.Ids,StringComparer.OrdinalIgnoreCase);
  while(list.Count<MaxPackagesPerChip){
   var next=fits.Where(f=>!list.Contains(f)).Select(f=>new{F=f,Gain=f.Ids.Count(x=>!covered.Contains(x))}).Where(x=>x.Gain>0)
    .OrderByDescending(x=>x.Gain).ThenByDescending(x=>x.F.Date).ThenByDescending(x=>x.F.Version).ThenBy(x=>x.F.Package.Bytes).FirstOrDefault();
   if(next==null)break;list.Add(next.F);covered.UnionWith(next.F.Ids);
  }
  return list;
 }
 public static List<TargetDeviceEntry> NetworkTargets(string app){var t=LoadTargets(Path.Combine(app,"database","network-targets.json"));return t==null||t.Devices==null?new List<TargetDeviceEntry>():t.Devices.Where(d=>!String.IsNullOrWhiteSpace(d.Core)).ToList();}
 public static List<DriverPackage> NetworkPackages(string app,PackageCatalog db){return PackagesForChips(db,NetworkTargets(app),new[]{Win11,Win10});}
 /// <summary>Chips of the network list that no DB package names (for the README of the pack).</summary>
 public static List<string> NetworkUncovered(string app,PackageCatalog db){
  return NetworkTargets(app).Where(c=>{var named=db.PackagesNaming(c.Core);return !new[]{Win11,Win10}.Any(os=>named.Any(p=>ChipFit.Of(p,DriverCatalog.Normalize(c.Core),c.Class,os)!=null));}).Select(c=>(c.Label??"")+" ("+c.Core+")").ToList();
 }
 static Device Target(TargetDeviceEntry e){var hw=(e.HardwareIds??new string[0]).Where(x=>!String.IsNullOrWhiteSpace(x)).ToArray();if(hw.Length==0)hw=new[]{e.Core};return new Device{Id="TARGET\\"+e.Core,Name=e.Label??"",Class=e.Class??"",Problem=28,HardwareIds=hw,CompatibleIds=e.CompatibleIds??new string[0]};}
 public static TargetList LoadTargets(string file){return File.Exists(file)?PackageFeed.Read<TargetList>(PackageFeed.ReadFile(file,8*1024*1024)):null;}
 /// <summary>Registered models with a device list (database\model-targets.json).</summary>
 public static List<string> Models(string app){var t=LoadTargets(Path.Combine(app,"database","model-targets.json"));return t==null||t.Models==null?new List<string>():t.Models.Where(m=>m.Devices!=null&&m.Devices.Count>0).Select(m=>m.Model).ToList();}
 public static List<Device> ModelDevices(string app,string model){var t=LoadTargets(Path.Combine(app,"database","model-targets.json"));var m=t==null||t.Models==null?null:t.Models.FirstOrDefault(x=>x.Model==model);return m==null?new List<Device>():m.Devices.Select(Target).ToList();}
 /// <summary>Devices of a model (or the network list) that no DB package covers, for the README.</summary>
 public static List<string> Uncovered(PackageCatalog db,IEnumerable<Device> devices){
  return devices.Where(d=>!new[]{Win11,Win10}.Any(os=>db.Find(d.HardwareIds,d.CompatibleIds,os,"",true).Any(m=>DriverCatalog.SpecificMatch(m.Rank,d.HardwareIds,d.CompatibleIds)))).Select(d=>(String.IsNullOrWhiteSpace(d.Name)?TierSearch.FriendlyName(d):d.Name)+" ("+CatalogLive.Core(d)+")").ToList();
 }
 public static long Estimate(IEnumerable<DriverPackage> packs){return packs.Sum(p=>p.Bytes);}
 /// <summary>
 /// Registered model this PC most likely is: the share of the model's target devices (database\model-targets.json) present on this PC by
 /// their device-specific IDs. At least 80% and at least 5 devices present; the best model wins. Null when none fits.
 /// A model whose firmware has no name (Unnamed) is only offered to a PC without a name (<paramref name="named"/> = false), and every one of its chips
 /// must be there with the same board ID: another maker's PC with the same CPU must not get its name. Devices that only appear once a driver is
 /// installed (under the audio co-processor or an audio controller) are left out of that.
 /// A model with a Processor (firebat R3 and R3 Lite: same board, same firmware name) needs that CPU, unless the CPU is not known.
 /// </summary>
 public static string DetectModel(string app,IEnumerable<Device> inventory,bool named=false,string processor=""){
  try{
   var t=LoadTargets(Path.Combine(app,"database","model-targets.json"));if(t==null||t.Models==null)return null;
   var present=new HashSet<string>(inventory.SelectMany(d=>(d.HardwareIds??new string[0]).Select(StripRev)),StringComparer.OrdinalIgnoreCase);
   string best=null;double bestScore=0;
   foreach(var m in t.Models){if(m.Devices==null||m.Devices.Count<5)continue;
    if(!String.IsNullOrEmpty(m.Processor)&&!String.IsNullOrEmpty(processor)&&processor.IndexOf(m.Processor,StringComparison.OrdinalIgnoreCase)<0)continue;
    if(m.Unnamed&&(named||!m.Devices.Where(d=>!LateDevice(d)).All(d=>BoardIds(d).Any(present.Contains))))continue;
    int hit=m.Devices.Count(d=>(d.HardwareIds??new string[0]).Select(StripRev).Any(present.Contains));double score=(double)hit/m.Devices.Count;
    if(hit>=5&&score>=0.8&&(score>bestScore||(score==bestScore&&best!=null&&m.Devices.Count>t.Models.First(x=>x.Model==best).Devices.Count))){best=m.Model;bestScore=score;}}
   return best;
  }catch{return null;}
 }
 static bool LateDevice(TargetDeviceEntry d){return new[]{"ACP\\","HDAUDIO\\","INTELAUDIO\\"}.Any(b=>(d.Core??"").StartsWith(b,StringComparison.OrdinalIgnoreCase));}
 static IEnumerable<string> BoardIds(TargetDeviceEntry d){var all=(d.HardwareIds??new string[0]).Select(StripRev).ToList();var board=all.Where(h=>h.Contains("&SUBSYS_")).ToList();return board.Count>0?board:all;}
 static string StripRev(string id){return System.Text.RegularExpressions.Regex.Replace(DriverCatalog.Normalize(id),@"&REV_[0-9A-F]+$","");}

 // ---------- building ----------
 /// <summary>
 /// Folder for a new pack. An unfinished pack with the same label (no manifest yet: an earlier run was stopped or the stick was full) is continued
 /// instead of starting a second folder next to it, so files already fetched are neither downloaded nor stored twice.
 /// </summary>
 /// <summary>Marker the program writes into a pack folder it creates and removes when the pack is complete: "kind|label".</summary>
 public const string PartialName="sellingpoint-pack.partial";
 static string NewPack(string drive,string label,string kind){
  string name=Safe(label,40);WriteRootReadme(drive);string mark=kind+"|"+label;
  // Only a folder this program started for the same kind and label is continued (its marker says so); a folder that merely has a similar name is never touched.
  try{var unfinished=new DirectoryInfo(Root(drive)).GetDirectories(name+"-*").Where(x=>!PackageTransfer.IsLink(x.FullName)&&Marked(x.FullName,mark)).OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();if(unfinished!=null)return unfinished.FullName;}catch(IOException){}catch(UnauthorizedAccessException){}
  string dir=Path.Combine(Root(drive),name+"-"+Stamp());int n=1;string d=dir;while(Directory.Exists(d))d=dir+"-"+(++n);Directory.CreateDirectory(d);
  File.WriteAllText(Path.Combine(d,PartialName),mark,new UTF8Encoding(false));return d;
 }
 static bool Marked(string dir,string mark){try{string f=Path.Combine(dir,PartialName);return File.Exists(f)&&new FileInfo(f).Length<=1024&&File.ReadAllText(f,Encoding.UTF8)==mark;}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
 /// <summary>Stop before a file that cannot fit instead of failing halfway through it (a full stick also cannot take the pack's list file).</summary>
 static void NeedSpace(string folder,long bytes){long free=Platform.FreeSpace(folder);if(free<bytes+32L*1024*1024)throw new IOException("저장할 곳의 공간이 부족합니다 (남은 공간 "+Size(free)+")");}
 /// <summary>A DB package into the pack: already there, or copied from a local pack/cache, or downloaded from Microsoft (SHA-256 pinned).</summary>
 public static string Put(DriverPackage p,string offlinePack,IEnumerable<string> localRoots,CancellationToken token,Action<string> progress){
  Directory.CreateDirectory(offlinePack);string dest=PackageOffline.LocalArchive(p,offlinePack);
  if(File.Exists(dest)){try{PackageTransfer.VerifyFile(dest,p.Sha256,p.Bytes);return dest;}catch(InvalidDataException){File.Delete(dest);}}
  {long have=0;try{var part=new FileInfo(dest+".part");if(part.Exists)have=Math.Min(part.Length,p.Bytes);}catch(IOException){}NeedSpace(offlinePack,p.Bytes-have);} // a download that is continued only needs the rest
  foreach(string root in localRoots.Where(r=>!String.IsNullOrEmpty(r))){string src;try{src=PackageOffline.LocalArchive(p,root);}catch(IOException){continue;}if(File.Exists(src)&&!String.Equals(Path.GetFullPath(src),Path.GetFullPath(dest),StringComparison.OrdinalIgnoreCase)){try{progress("복사 · "+p.Title);return PackageOffline.CopyVerified(p,src,offlinePack,token);}catch(InvalidDataException){}}}
  return PackageTransfer.Download(p,offlinePack,token,progress);
 }
 static void Finish(string dir,PackManifest m,PackResult r,string readme){
  m.CreatedUtc=DateTime.UtcNow.ToString("o");m.AppVersion=Diagnostics.AppVersionText;m.Bytes=r.Bytes;m.Incomplete=r.Failed.Count>0;
  PackageFeed.AtomicWrite(Path.Combine(dir,ManifestName),PackageFeed.Write(m));
  // What was fetched is usable now. With failures the marker stays, so the next run continues in this folder instead of starting a second one.
  if(!m.Incomplete){try{File.Delete(Path.Combine(dir,PartialName));}catch(IOException){}catch(UnauthorizedAccessException){}}
  File.WriteAllText(Path.Combine(dir,"README-KO.txt"),readme,new UTF8Encoding(true));
 }
 static string ReadmeText(string what,PackManifest m){
  var s=new StringBuilder();
  s.AppendLine("셀링포인트 드라이버 도우미 · "+what);s.AppendLine();
  s.AppendLine("사용법: 이 USB를 드라이버가 필요한 PC에 꽂고 셀링포인트 드라이버 도우미를 실행하세요(이 USB의 SellingPoint-DriverHelper 폴더에도 프로그램이 있습니다).");
  s.AppendLine("인터넷이 없어도 이 폴더의 드라이버를 자동으로 찾아, 전자서명과 파일 해시를 확인한 뒤 설치합니다.");s.AppendLine();
  s.AppendLine("주의: 드라이버의 저작권은 각 제조사에 있습니다. 이 폴더는 Microsoft 공식 서버에서 받은 원본(또는 본인 PC의 백업)이며,");
  s.AppendLine("본인 PC를 복구하는 용도로만 쓰세요. 다른 사람에게 나눠 주거나 인터넷에 올리지 마세요.");s.AppendLine();
  if(m.Contents.Count>0){s.AppendLine("들어 있는 드라이버");foreach(string c in m.Contents)s.AppendLine("  · "+c);s.AppendLine();}
  if(m.Missing.Count>0){s.AppendLine("Microsoft 서버에 없어 담지 못한 장치 (제조사 홈페이지 드라이버를 이 폴더의 Drivers 폴더에 풀어 넣으면 함께 찾습니다)");foreach(string c in m.Missing)s.AppendLine("  · "+c);}
  return s.ToString();
 }
 static void WriteRootReadme(string drive){
  try{string dir=Root(drive);Directory.CreateDirectory(dir);string f=Path.Combine(dir,"README-KO.txt");if(File.Exists(f))return;
   File.WriteAllText(f,"셀링포인트 드라이버 도우미가 만든 드라이버 폴더입니다.\r\n- 각 폴더: 인터넷이 없는 PC에서 쓸 드라이버 (Microsoft 공식 서버에서 받은 원본)\r\n- "+Requests+": 인터넷이 없는 PC가 남긴 장치 목록. 인터넷 되는 PC에서 프로그램을 실행하면 이 목록에 맞는 드라이버를 받아 줍니다.\r\n본인 PC 복구용입니다. 다른 사람에게 배포하지 마세요.\r\n",new UTF8Encoding(true));}catch{}
 }
 static PackResult DbPack(string drive,string kind,string label,string what,List<DriverPackage> packs,List<string> missing,IEnumerable<string> localRoots,CancellationToken token,Action<string> progress){
  string dir=NewPack(drive,label,kind);var r=new PackResult{Folder=dir};var m=new PackManifest{Kind=kind,Label=label};
  string offline=Path.Combine(dir,"offline-pack");int n=0;
  foreach(var p in packs){token.ThrowIfCancellationRequested();progress((++n)+"/"+packs.Count+" · "+p.Title+" ("+Size(p.Bytes)+")");
   try{Put(p,offline,localRoots,token,progress);r.Packages++;r.Bytes+=p.Bytes;m.Contents.Add(p.Title);}
   catch(OperationCanceledException){throw;}catch(Exception ex){r.Failed.Add(p.Title+" · "+ex.Message);}}
  m.Missing.AddRange(missing);r.Missing.AddRange(missing);Finish(dir,m,r,ReadmeText(what,m));return r;
 }
 public static PackResult BuildModel(string app,PackageCatalog db,string model,string drive,IEnumerable<string> localRoots,CancellationToken token,Action<string> progress){
  var devices=ModelDevices(app,model);if(devices.Count==0)throw new InvalidDataException(model+" 모델의 장치 목록이 없습니다.");
  var packs=PackagesFor(db,devices,new[]{Win11,Win10});if(packs.Count==0)throw new InvalidDataException("DB에 "+model+"용 드라이버가 없습니다.");
  return DbPack(drive,"model",model,model+" 전용 드라이버",packs,Uncovered(db,devices),localRoots,token,progress);
 }
 public static PackResult BuildNetwork(string app,PackageCatalog db,string drive,IEnumerable<string> localRoots,CancellationToken token,Action<string> progress){
  var packs=NetworkPackages(app,db);if(packs.Count==0)throw new InvalidDataException("DB에 네트워크 드라이버가 없습니다.");
  return DbPack(drive,"network","인터넷연결용-랜-와이파이","인터넷 연결용 드라이버 모음 (유선 랜·와이파이·USB 랜·USB 와이파이·아이폰 USB 테더링)",packs,NetworkUncovered(app,db),localRoots,token,progress);
 }
 /// <summary>
 /// Pack for a device list saved by another PC: DB packages first (pinned), then the Microsoft Update Catalog for devices the DB does not cover
 /// (downloaded, hash and signature checked, unpacked into Drivers\). The request file moves into the pack when done.
 /// </summary>
 public static PackResult BuildRequest(PackageCatalog db,UsbRequest request,string drive,string cache,IEnumerable<string> localRoots,CancellationToken token,Action<string> log,Action<string> progress){
  var os=CatalogLive.ReportWindows(request.Report);var devices=CatalogLive.ReportDevices(request.Report).Where(d=>TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d)).ToList();
  string dir=NewPack(drive,request.Label,"request");var r=new PackResult{Folder=dir};var m=new PackManifest{Kind="request",Label=request.Label,Windows=request.Report.WindowsVersion};
  var packs=PackagesFor(db,devices,new[]{os});string offline=Path.Combine(dir,"offline-pack");int n=0;
  var covered=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var p in packs){token.ThrowIfCancellationRequested();progress("DB "+(++n)+"/"+packs.Count+" · "+p.Title);
   try{Put(p,offline,localRoots,token,progress);r.Packages++;r.Bytes+=p.Bytes;m.Contents.Add(p.Title);foreach(var d in devices)if(db.Find(d.HardwareIds,d.CompatibleIds,os,"",true).Any(x=>x.Package.Sha256==p.Sha256&&DriverCatalog.SpecificMatch(x.Rank,d.HardwareIds,d.CompatibleIds)))covered.Add(d.Id);}
   catch(OperationCanceledException){throw;}catch(Exception ex){r.Failed.Add(p.Title+" · "+ex.Message);}}
  var rest=devices.Where(d=>!covered.Contains(d.Id)).ToList();
  if(rest.Count>0){
   var report=new DiagnosticReport{WindowsVersion=request.Report.WindowsVersion,Model=request.Label,Devices=request.Report.Devices.Where(x=>rest.Any(d=>d.Id=="LIST\\"+x.Number)).ToList()};
   string old=CatalogLive.Cache;if(CatalogLive.Cache==null)CatalogLive.Cache=cache;
   {string drivers=Path.Combine(dir,"Drivers");if(Directory.Exists(drivers))Directory.Delete(drivers,true);} // continuing an unfinished pack: unpacked again from this PC's cache
   try{var built=CatalogLive.BuildPackInto(report,Path.Combine(dir,"Drivers"),cache,token,log,progress);r.Folders+=built.Downloaded;m.Contents.AddRange(built.Titles);m.Missing.AddRange(built.Missing);r.Missing.AddRange(built.Missing);r.Failed.AddRange(built.Failed);}
   finally{CatalogLive.Cache=old;}
  }
  Finish(dir,m,r,ReadmeText(request.Label+" 전용 드라이버 (그 PC가 저장한 장치 목록 기준)",m));
  // The request is closed only when everything could be fetched; after a failed download it stays, so "그 PC용 드라이버 받기" can be tried again
  // (what was already downloaded is reused from this PC's cache).
  if(r.Failed.Count==0){try{File.Move(request.File,Path.Combine(dir,"request-"+Path.GetFileName(request.File)));}catch(Exception ex){log("요청 파일 정리 실패: "+ex.Message);}}
  else log("받기 실패 "+r.Failed.Count+"개 · 요청을 USB에 남겨 둡니다 (다시 시도 가능)");
  return r;
 }
 /// <summary>
 /// Format prep on the PC itself: its installed third-party drivers (pnputil export, the person's own copy) plus the DB packages for its devices.
 /// After a clean install the program finds both on the drive; for each device Windows' rank, then date and version decide.
 /// </summary>
 /// <summary>Room kept for the pnputil export of this PC's drivers (a mini PC's third-party drivers are usually 0.3–1.5 GB).</summary>
 public const long BackupRoom=1536L*1024*1024,CatalogRoom=1024L*1024*1024;
 public static PackResult BuildThisPc(PackageCatalog db,List<Device> inventory,string label,string drive,IEnumerable<string> localRoots,Version os,CancellationToken token,Action<string> log,Action<string> progress){
  string dir=NewPack(drive,label,"thispc");var r=new PackResult{Folder=dir};var m=new PackManifest{Kind="thispc",Label=label,Windows=os==null?"":os.ToString()};
  string backup=Path.Combine(dir,"backup");
  // Continuing an unfinished pack: a finished export (it has its list file) is kept as it is — it may be the only copy of the drivers from before a format.
  // Only an export that was interrupted is started again.
  if(File.Exists(Path.Combine(backup,DriverSources.ManifestName)))log("이전에 만든 이 PC 드라이버 백업을 그대로 둡니다: "+backup);
  else{
  progress("이 PC의 드라이버 백업 (pnputil) · 시간이 걸릴 수 있습니다");
  if(Directory.Exists(backup))Directory.Delete(backup,true);
  Directory.CreateDirectory(backup);NeedSpace(backup,BackupRoom);
  Platform.Backup(backup,log);
  DriverSources.WriteManifest(backup,new BackupManifest{App="SellingPoint Driver Helper "+Diagnostics.AppVersionText,Model=label,CreatedUtc=DateTime.UtcNow.ToString("o"),WindowsVersion=m.Windows,DeviceCount=inventory.Count,HardwareIds=Diagnostics.SafeIds(inventory.SelectMany(d=>d.HardwareIds??new string[0]).ToArray())});
  }
  m.Contents.Add("이 PC에 설치된 드라이버 백업 ("+Directory.GetDirectories(backup).Length+"개)");
  var targets=inventory.Where(d=>!TierSearch.Accessory(d)&&(TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d)||ThirdParty(d))).ToList();
  var packs=PackagesFor(db,targets,new[]{os??Win11});string offline=Path.Combine(dir,"offline-pack");int n=0;
  foreach(var p in packs){token.ThrowIfCancellationRequested();progress("DB "+(++n)+"/"+packs.Count+" · "+p.Title);
   try{Put(p,offline,localRoots,token,progress);r.Packages++;r.Bytes+=p.Bytes;m.Contents.Add(p.Title);}catch(OperationCanceledException){throw;}catch(Exception ex){r.Failed.Add(p.Title+" · "+ex.Message);}}
  Finish(dir,m,r,ReadmeText(label+" · 포맷 전 준비 (이 PC 드라이버 백업 + 최신 공식 드라이버)",m));
  return r;
 }
 /// <summary>Device runs a third-party driver (oemNN.inf) — after a clean install it will need it again.</summary>
 public static bool ThirdParty(Device d){string inf=Path.GetFileName((d.Inf??"").Trim());return d.Problem==0&&inf.StartsWith("oem",StringComparison.OrdinalIgnoreCase)&&inf.EndsWith(".inf",StringComparison.OrdinalIgnoreCase);}
 /// <summary>Files and folders of the program that make a copy work on its own (everything else in the folder stays: driver packs, logs, other files).</summary>
 public static readonly string[] ProgramFiles={"Start.cmd","Launch.ps1","Build-from-source.cmd","SellingPointDriverHelper.exe","SellingPointDriverHelper.exe.config","version.txt","build-stamp.txt","README-KO.txt","LEGAL-KO.md","LICENSE.txt","SHA256SUMS.txt"};
 public static readonly string[] ProgramFolders={"src","database"};
 /// <summary>Copy the program (only its own files, see <see cref="ProgramFiles"/>) to the drive so the drive works on its own; skipped when it already runs from there.</summary>
 public static string CopyProgram(string app,string drive,Action<string> log){
  string source=Path.GetFullPath(app);string appRoot=Path.GetPathRoot(source);if(String.Equals(appRoot,Path.GetPathRoot(Path.GetFullPath(drive)),StringComparison.OrdinalIgnoreCase))return null;
  if(!File.Exists(Path.Combine(source,"src","DriverHelper.cs"))&&!File.Exists(Path.Combine(source,"SellingPointDriverHelper.exe")))throw new IOException("프로그램 폴더를 찾지 못했습니다: "+source);
  string dest=Path.Combine(drive,ProgramFolder);long total=0;
  Action<string,string> copyFile=(src,dst)=>{total+=new FileInfo(src).Length;if(total>200L*1024*1024)throw new IOException("프로그램 폴더가 너무 큽니다");Directory.CreateDirectory(Path.GetDirectoryName(dst));File.Copy(src,dst,true);};
  Action<string,string> copyDir=null;copyDir=(src,dst)=>{
   foreach(string f in Directory.GetFiles(src)){string n=Path.GetFileName(f);if(n.EndsWith(".log",StringComparison.OrdinalIgnoreCase)||n.EndsWith(".part",StringComparison.OrdinalIgnoreCase))continue;copyFile(f,Path.Combine(dst,n));}
   foreach(string d in Directory.GetDirectories(src))if(!PackageTransfer.IsLink(d))copyDir(d,Path.Combine(dst,Path.GetFileName(d)));};
  foreach(string f in ProgramFiles){string src=Path.Combine(source,f);if(File.Exists(src))copyFile(src,Path.Combine(dest,f));}
  foreach(string d in ProgramFolders){string src=Path.Combine(source,d);if(Directory.Exists(src))copyDir(src,Path.Combine(dest,d));}
  log("프로그램을 USB에도 복사했습니다: "+dest);return dest;
 }
}
}
