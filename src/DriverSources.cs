using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace SellingPoint {
/// <summary>
/// Driver material the user carries on a USB stick (or any other drive) for a PC that has no internet after a format.
/// Nothing here is redistributed by SellingPoint: the folders are produced by the user, on the user's own PC
/// (pre-format backup = pnputil /export-driver of that PC) or by the user's own download from official servers
/// (offline LAN pack prepared on another PC). The helper only locates and installs them.
/// </summary>
public sealed class DriverSource {
 public enum Kinds { Backup, OfflinePack, InfFolder }
 public Kinds Kind; public string Path; public string Model; public string Label;
}
[DataContract] public sealed class BackupManifest {
 [DataMember] public int Schema=1;
 [DataMember] public string App,Model,CreatedUtc,WindowsVersion,MachineModel;
 [DataMember] public int DeviceCount;
 [DataMember] public string[] HardwareIds;
}
public static class DriverSources {
 public const string BackupPrefix="SellingPoint-DriverBackup-";
 public const string OfflinePrefix="SellingPoint-Offline-";
 public const string ManifestName="sellingpoint-backup.json";
 /// <summary>A folder whose name contains one of these holds drivers ("Drivers", "M8_Driver", "GMKtec 드라이버").</summary>
 public static readonly string[] InfFolderNames={"driver","드라이버"};
 static readonly HashSet<string> Skip=new HashSet<string>(new[]{"System Volume Information","Windows","Windows.old","Program Files","Program Files (x86)","ProgramData","Users","PerfLogs","Recovery","Config.Msi","Documents and Settings","node_modules",".git"},StringComparer.OrdinalIgnoreCase);
 internal static Func<IEnumerable<string>> RootProbe=()=>{
  var list=new List<string>();string system="";try{system=System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))??"";}catch{}
  foreach(var drive in DriveInfo.GetDrives()){try{if(!drive.IsReady||drive.DriveType==DriveType.CDRom||drive.DriveType==DriveType.Network||drive.DriveType==DriveType.Ram)continue;if(String.Equals(drive.Name,system,StringComparison.OrdinalIgnoreCase))continue;if(CloudDrive(drive.VolumeLabel))continue;list.Add(drive.RootDirectory.FullName);}catch{}}
  return list;
 };
 /// <summary>
 /// Cloud drives that appear as a local disk ("Google Drive" for desktop: a fixed FAT32 drive). Listing their folders fetches them from the internet,
 /// so the three-level folder scan took minutes on the maintainer's PC (2026-12-02). Drivers are not kept there.
 /// </summary>
 public static bool CloudDrive(string label){
  string l=(label??"").Trim();
  foreach(string c in new[]{"Google Drive","GoogleDrive","pCloud","Box","Dropbox","MEGA","iCloud","NAVER MYBOX","MYBOX"})if(l.StartsWith(c,StringComparison.OrdinalIgnoreCase))return true;
  return false;
 }
 /// <summary>Scan the given roots (drive roots, program folder; three levels deep) for driver packs made by this program, backup folders, offline packs and plain INF folders.</summary>
 public static List<DriverSource> Discover(IEnumerable<string> roots){
  var found=new List<DriverSource>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(string root in roots){
   foreach(string dir in Candidates(root,3)){
    if(!seen.Add(dir))continue;string name=System.IO.Path.GetFileName(dir);
    try{
     if(File.Exists(System.IO.Path.Combine(dir,UsbPacks.ManifestName))){AddPack(found,dir);continue;}
     if(name.StartsWith(BackupPrefix,StringComparison.OrdinalIgnoreCase)||File.Exists(System.IO.Path.Combine(dir,ManifestName))){var manifest=ReadManifest(dir);found.Add(new DriverSource{Kind=DriverSource.Kinds.Backup,Path=dir,Model=manifest!=null?manifest.Model:"",Label="포맷 전 백업 · "+(manifest!=null&&!String.IsNullOrEmpty(manifest.Model)?manifest.Model:name)});}
     else if(name.StartsWith(OfflinePrefix,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(System.IO.Path.Combine(dir,"offline-pack")))found.Add(new DriverSource{Kind=DriverSource.Kinds.OfflinePack,Path=System.IO.Path.Combine(dir,"offline-pack"),Label="USB 랜팩 · "+name});
     else if(name.Equals("offline-pack",StringComparison.OrdinalIgnoreCase)&&!File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dir),UsbPacks.ManifestName)))found.Add(new DriverSource{Kind=DriverSource.Kinds.OfflinePack,Path=dir,Label="USB 드라이버 팩 · "+dir});
     else if(!name.StartsWith("SellingPoint",StringComparison.OrdinalIgnoreCase)&&InfFolderNames.Any(n=>name.IndexOf(n,StringComparison.OrdinalIgnoreCase)>=0)&&!File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dir),UsbPacks.ManifestName))&&HasInf(dir,3))found.Add(new DriverSource{Kind=DriverSource.Kinds.InfFolder,Path=dir,Label="드라이버 폴더 · "+dir});
    }catch(IOException){}catch(UnauthorizedAccessException){}
   }
  }
  return found.GroupBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
 }
 /// <summary>A pack made by "USB에 드라이버 담기": its offline-pack, Drivers and backup folders.</summary>
 static void AddPack(List<DriverSource> found,string dir){
  PackManifest m=null;try{m=PackageFeed.Read<PackManifest>(PackageFeed.ReadFile(System.IO.Path.Combine(dir,UsbPacks.ManifestName),1024*1024));}catch{}
  string label=m!=null&&!String.IsNullOrWhiteSpace(m.Label)?m.Label:System.IO.Path.GetFileName(dir);
  string pack=System.IO.Path.Combine(dir,"offline-pack"),drivers=System.IO.Path.Combine(dir,"Drivers"),backup=System.IO.Path.Combine(dir,"backup");
  if(Directory.Exists(pack))found.Add(new DriverSource{Kind=DriverSource.Kinds.OfflinePack,Path=pack,Label="USB 드라이버 · "+label});
  if(Directory.Exists(backup))found.Add(new DriverSource{Kind=DriverSource.Kinds.Backup,Path=backup,Model=label,Label="포맷 전 백업 · "+label});
  if(Directory.Exists(drivers)&&HasInf(drivers,3))found.Add(new DriverSource{Kind=DriverSource.Kinds.InfFolder,Path=drivers,Label="USB 드라이버 · "+label});
 }
 /// <summary>Where driver material can be: every other drive, the program's own folder, and SellingPoint-USB-Drivers copied to the Windows drive.</summary>
 public static List<string> DefaultRoots(string app){
  var roots=new List<string>(RootProbe());
  try{if(!String.IsNullOrEmpty(app))roots.Add(System.IO.Path.GetFullPath(app));}catch{}
  try{string sys=System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));if(!String.IsNullOrEmpty(sys)){string usb=System.IO.Path.Combine(sys,UsbPacks.Folder);if(Directory.Exists(usb))roots.Add(usb);}}catch{}
  return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
 }
 /// <summary>Driver store of the previous Windows (C:\Windows.old after a reinstall without deleting the partition) — this PC's own drivers.</summary>
 internal static Func<string> PreviousWindowsStore=()=>{try{string sys=System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));return System.IO.Path.Combine(sys,"Windows.old","Windows","System32","DriverStore","FileRepository");}catch{return null;}};
 /// <summary>A "Drivers" folder at the root of the Windows drive (some makers ship their drivers there; people copy driver ZIPs there too).</summary>
 internal static Func<string> SystemDriversFolder=()=>{try{return System.IO.Path.Combine(System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)),"Drivers");}catch{return null;}};
 public static List<DriverSource> DiscoverAll(IEnumerable<string> roots,IEnumerable<string> extraFolders){
  var list=new List<DriverSource>();
  try{list.AddRange(Discover(roots));}catch{}
  string sysDrivers=SystemDriversFolder();try{if(!String.IsNullOrEmpty(sysDrivers)&&Directory.Exists(sysDrivers)&&HasInf(sysDrivers,3))list.Add(new DriverSource{Kind=DriverSource.Kinds.InfFolder,Path=sysDrivers,Label="드라이버 폴더 · "+sysDrivers});}catch{}
  string old=PreviousWindowsStore();try{if(!String.IsNullOrEmpty(old)&&Directory.Exists(old))list.Add(new DriverSource{Kind=DriverSource.Kinds.InfFolder,Path=old,Label="이전 Windows의 드라이버 (Windows.old)"});}catch{}
  foreach(string f in extraFolders??new string[0])if(Directory.Exists(f))list.Add(new DriverSource{Kind=DriverSource.Kinds.InfFolder,Path=System.IO.Path.GetFullPath(f),Label="추가한 폴더 · "+f});
  return list.GroupBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
 }
 public static List<DriverSource> DiscoverRemovable(){try{return Discover(RootProbe());}catch{return new List<DriverSource>();}}
 static IEnumerable<string> Candidates(string root,int depth){
  string[] subs;try{if(!Directory.Exists(root))yield break;subs=Directory.GetDirectories(root);}catch(IOException){yield break;}catch(UnauthorizedAccessException){yield break;}
  foreach(string sub in subs){
   bool reparse;try{reparse=(File.GetAttributes(sub)&FileAttributes.ReparsePoint)!=0;}catch{continue;}
   if(reparse)continue;string name=System.IO.Path.GetFileName(sub);if(name.StartsWith("$")||Skip.Contains(name))continue;
   yield return sub;
   if(depth>1)foreach(string deeper in Candidates(sub,depth-1))yield return deeper;
  }
 }
 static bool HasInf(string dir,int depth){
  try{if(DriverCatalog.HasFile(dir,".inf"))return true;if(depth<=1)return false;foreach(string sub in Directory.GetDirectories(dir))if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0&&HasInf(sub,depth-1))return true;}catch(IOException){}catch(UnauthorizedAccessException){}
  return false;
 }
 public static BackupManifest ReadManifest(string dir){
  string file=System.IO.Path.Combine(dir,ManifestName);if(!File.Exists(file))return null;
  try{var m=PackageFeed.Read<BackupManifest>(PackageFeed.ReadFile(file,1024*1024));if(m==null||m.Schema!=1)return null;return m;}catch{return null;}
 }
 public static string BackupFolderName(string model){
  string safe=new string((model??"PC").Where(c=>!System.IO.Path.GetInvalidFileNameChars().Contains(c)&&c!=' ').ToArray());if(safe.Length==0)safe="PC";if(safe.Length>40)safe=safe.Substring(0,40);
  return BackupPrefix+safe+"-"+DateTime.Now.ToString("yyyyMMdd-HHmm");
 }
 public static void WriteManifest(string dir,BackupManifest manifest){PackageFeed.AtomicWrite(System.IO.Path.Combine(dir,ManifestName),PackageFeed.Write(manifest));}
 /// <summary>Prefer a backup made for the selected model, then any backup, then packs, then plain folders.</summary>
 public static List<DriverSource> Prioritise(List<DriverSource> sources,string model){
  return sources.OrderBy(s=>s.Kind==DriverSource.Kinds.Backup&&String.Equals(s.Model,model,StringComparison.OrdinalIgnoreCase)?0:s.Kind==DriverSource.Kinds.Backup?1:s.Kind==DriverSource.Kinds.OfflinePack?2:3).ThenBy(s=>s.Path,StringComparer.OrdinalIgnoreCase).ToList();
 }
 public static void SelfTest(){
  string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"sp-sources-"+Guid.NewGuid().ToString("N"));
  try{
   string backup=System.IO.Path.Combine(root,"usb",BackupPrefix+"GMKtecM8-20261006-1200");Directory.CreateDirectory(backup);WriteManifest(backup,new BackupManifest{Model="GMKtec M8",DeviceCount=3,HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125"}});
   string pack=System.IO.Path.Combine(root,"usb",OfflinePrefix+"20261006-1","offline-pack");Directory.CreateDirectory(pack);
   string plain=System.IO.Path.Combine(root,"usb","Drivers","lan");Directory.CreateDirectory(plain);File.WriteAllText(System.IO.Path.Combine(plain,"x.inf"),"[Version]");
   Directory.CreateDirectory(System.IO.Path.Combine(root,"usb","Photos"));Directory.CreateDirectory(System.IO.Path.Combine(root,"usb","System Volume Information"));
   var found=Discover(new[]{System.IO.Path.Combine(root,"usb"),System.IO.Path.Combine(root,"missing")});
   if(found.Count!=3)throw new Exception("Discover count "+found.Count);
   var ordered=Prioritise(found,"GMKtec M8");
   if(ordered[0].Kind!=DriverSource.Kinds.Backup||ordered[0].Model!="GMKtec M8"||ordered[1].Kind!=DriverSource.Kinds.OfflinePack||!ordered[1].Path.EndsWith("offline-pack")||ordered[2].Kind!=DriverSource.Kinds.InfFolder)throw new Exception("Prioritise order");
   if(!BackupFolderName("미니스포럼 UM890pro").StartsWith(BackupPrefix+"미니스포럼UM890pro-"))throw new Exception("Backup folder name");
   if(ReadManifest(plain)!=null)throw new Exception("Manifest absent");
   if(!CloudDrive("Google Drive")||!CloudDrive("pCloud Drive")||CloudDrive("새 볼륨")||CloudDrive("USB DRIVE")||CloudDrive(null))throw new Exception("cloud drives are not scanned");
   Console.WriteLine("PASS USB driver source discovery: backup manifest, offline pack, INF folder, noise folders ignored, cloud drives skipped, priority order");
  }finally{try{Directory.Delete(root,true);}catch{}}
 }
}
}
