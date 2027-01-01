using System;using System.IO;using System.IO.Compression;using System.Linq;using System.Collections.Generic;using System.Runtime.Serialization;using System.Threading;
namespace SellingPoint {
[DataContract] public class MiniPcProfile {
 [DataMember] public int Schema=1;
 [DataMember] public string Model;
 [DataMember] public string[] HardwareIds=new string[0];
 public void Validate(){if(Schema!=1||!MiniPcProfiles.ValidName(Model)||HardwareIds==null||HardwareIds.Length==0||HardwareIds.Length>4096||HardwareIds.Any(h=>Diagnostics.SafeId(h)!=h))throw new InvalidDataException("등록된 모델과 모델 수준 하드웨어 ID가 필요합니다.");}
 public bool Matches(string[] hardware){return (hardware??new string[0]).Select(DriverCatalog.Normalize).Intersect(HardwareIds,StringComparer.OrdinalIgnoreCase).Any();}
}
public static class MiniPcProfiles {
 // Index = bundled file name (mini-pc-model-<index>.json); append only, never reorder.
 public static readonly string[] Models={"GMKtec M8","GMKtec G3","GMKtec G3s","GMKtec G2 Plus","GMKtec K12","미니스포럼 UM890pro","미니스포럼 M2","GEEKCOM A7 MAX","firebat AM02","에이스매직 카무이 R3","GMKtec G3 Ultra","GMKtec M3S","firebat F1 (7640HS)","firebat R3 (7430U)","젠머신 H155","젠머신 H6600","firebat R3 Lite (5625U)"};
 public static bool ValidName(string model){return !String.IsNullOrWhiteSpace(model)&&model==model.Trim()&&model.Length<=80&&model!="기타"&&model!="."&&model!=".."&&!model.Any(c=>Char.IsControl(c)||Path.GetInvalidFileNameChars().Contains(c));}
 public static string FileName(string root,string model){if(!ValidName(model))throw new InvalidDataException("모델명은 1~80자이며 파일명에 사용할 수 없는 문자는 제외하세요.");int index=Array.IndexOf(Models,model);string key;if(index>=0)key=index.ToString();else using(var hash=System.Security.Cryptography.SHA256.Create())key=BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(model))).Replace("-","").ToLowerInvariant();return Path.Combine(root,"mini-pc-model-"+key+".json");}
 public static string[] ListModels(string root){var names=new List<string>(Models);string file=Path.Combine(root,"mini-pc-names.json");if(File.Exists(file)){var extra=PackageFeed.Read<string[]>(PackageFeed.ReadFile(file,65536));if(extra==null||extra.Length>256||extra.Any(x=>!ValidName(x)))throw new InvalidDataException("사용자 모델 목록 오류");names.AddRange(extra);}foreach(string p in Directory.Exists(root)?Directory.GetFiles(root,"mini-pc-model-*.json"):new string[0]){var profile=PackageFeed.Read<MiniPcProfile>(PackageFeed.ReadFile(p,4*1024*1024));profile.Validate();names.Add(profile.Model);}return names.Distinct().ToArray();}
 /// <summary>Pseudo-model for a PC that is not in the list: every device of this PC is in scope (DB → Windows Update → USB material).</summary>
 public const string AutoModel="내 모델이 없어요 · 이 PC 자동";
 /// <summary>Model buttons: only models that have device data (bundled or imported) plus names the user added; built-in names without data are hidden.</summary>
 public static string[] ListSupported(string root){
  var bundled=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"database","models");var withData=new List<string>();
  foreach(string dir in new[]{bundled,root})if(Directory.Exists(dir))foreach(string f in Directory.GetFiles(dir,"mini-pc-model-*.json")){try{var pr=PackageFeed.Read<MiniPcProfile>(PackageFeed.ReadFile(f,4*1024*1024));pr.Validate();withData.Add(pr.Model);}catch{}}
  var added=new List<string>();string file=Path.Combine(root,"mini-pc-names.json");if(File.Exists(file)){try{added.AddRange(PackageFeed.Read<string[]>(PackageFeed.ReadFile(file,65536))??new string[0]);}catch{}}
  return Models.Where(withData.Contains).Concat(withData.Where(m=>!Models.Contains(m)).OrderBy(m=>m)).Concat(added).Where(ValidName).Distinct().ToArray();
 }
 public static void AddName(string root,string model){FileName(root,model);var names=ListModels(root).Concat(new[]{model}).Distinct().Where(x=>!Models.Contains(x)).ToArray();if(names.Length>256)throw new InvalidDataException("사용자 모델은 최대 256개입니다.");Directory.CreateDirectory(root);PackageFeed.AtomicWrite(Path.Combine(root,"mini-pc-names.json"),PackageFeed.Write(names));}
 public static MiniPcProfile Load(string root,string model){string file=FileName(root,model);if(!File.Exists(file))file=FileName(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"database","models"),model);if(!File.Exists(file))return null;var profile=PackageFeed.Read<MiniPcProfile>(PackageFeed.ReadFile(file,4*1024*1024));profile.Validate();if(profile.Model!=model)throw new InvalidDataException("모델 등록 파일 불일치");return profile;}
 public static MiniPcProfile Import(string path,string model){
  byte[] bytes;
  if(Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase)){using(var zip=ZipFile.OpenRead(path)){var entries=zip.Entries.Where(e=>e.FullName=="devices.json").ToArray();if(entries.Length!=1||entries[0].Length>4*1024*1024)throw new InvalidDataException("기기 등록 ZIP의 devices.json이 필요합니다.");using(var s=entries[0].Open())using(var memory=new MemoryStream()){byte[] buffer=new byte[8192];int count;while((count=s.Read(buffer,0,buffer.Length))>0){if(memory.Length+count>4*1024*1024)throw new InvalidDataException("기기 자료 크기 초과");memory.Write(buffer,0,count);}bytes=memory.ToArray();}}}
  else bytes=PackageFeed.ReadFile(path,4*1024*1024);
  var report=PackageFeed.Read<DiagnosticReport>(bytes);
  string[] ids;
  if(report!=null&&report.Devices!=null&&report.Devices.Count>0){if(!String.IsNullOrEmpty(report.RegisteredModel)&&report.RegisteredModel!=model)throw new InvalidDataException("자료에 지정된 모델과 선택 모델이 다릅니다.");if(report.Schema!=1||report.Architecture!="x64"||report.Devices.Count>4096)throw new InvalidDataException("x64 기기 자료가 필요합니다.");ids=Diagnostics.ModelIds(report.Devices);}
  else {var profile=PackageFeed.Read<MiniPcProfile>(bytes);profile.Validate();if(profile.Model!=model)throw new InvalidDataException("선택한 모델과 등록 자료의 모델이 다릅니다.");ids=profile.HardwareIds;}
  var result=new MiniPcProfile{Model=model,HardwareIds=ids};result.Validate();return result;
 }
 public static void Save(string root,MiniPcProfile profile){profile.Validate();var previous=Load(root,profile.Model);if(previous!=null)profile.HardwareIds=previous.HardwareIds.Concat(profile.HardwareIds).Distinct().ToArray();profile.Validate();AddName(root,profile.Model);PackageFeed.AtomicWrite(FileName(root,profile.Model),PackageFeed.Write(profile));}
}
public static class PackageSelection {
 public static List<PackageMatch> Distinct(IEnumerable<PackageMatch> matches){return matches.GroupBy(m=>(m.Driver.Hash??m.Package.Id)+"|"+m.Driver.Inf.ToUpperInvariant()+"|"+m.Driver.DriverVersion).Select(g=>g.OrderBy(m=>m.Rank).ThenBy(m=>m.Package.Bytes).First()).OrderBy(m=>m.Rank).ThenByDescending(m=>DriverCatalog.ParseDate(m.Driver.DriverDate)).ThenByDescending(m=>VersionOf(m.Driver.DriverVersion)).ThenBy(m=>m.Package.Bytes).ToList();} // Windows order: rank, then newest date, then highest version
 public static Version VersionOf(string value){Version version;return Version.TryParse(value,out version)?version:new Version(0,0);}
 public static bool Automatic(PackageMatch match,string current,int problem,bool competing){Version version;if(competing||!DriverCatalog.HardwareIdMatch(match.Rank)||!Version.TryParse(match.Driver.DriverVersion,out version))return false;if(problem==28)return true;Version installed;return problem==0&&Version.TryParse(current,out installed)&&version>installed;}
 // Historical feeds are reverified using the connected publisher key; unsigned JSON is never a package source.
 public static PackageCatalog History(string app,string state,PackageCatalog latest,Action<string> log){
  var packages=new List<DriverPackage>(latest.Packages);packages.AddRange(PackageCatalog.Load(Path.Combine(app,"database","packages.json"),true).Packages);
  string config=Path.Combine(state,"update-source.json");
  if(File.Exists(config)){var profile=PackageFeed.Read<FeedProfile>(PackageFeed.ReadFile(config,16384));profile.Validate();string current=PackageFeed.CachePath(state,profile);foreach(string file in Directory.GetFiles(state,Path.GetFileName(current)+".history-*.json")){try{var old=PackageFeed.Verify(PackageFeed.ReadFile(file,PackageFeed.MaxBytes),profile,1,false);packages.AddRange(old.Catalog.Packages);}catch(Exception ex){log("이전 DB 제외: "+ex.Message);}}}
  return new PackageCatalog{Packages=packages.GroupBy(p=>p.Id).Select(g=>g.First()).ToList()};
 }
}
}
