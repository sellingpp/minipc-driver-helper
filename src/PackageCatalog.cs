using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
namespace SellingPoint {
[DataContract] public class PackageFile {
 [DataMember] public string Path,Sha256;
 [DataMember] public long Bytes;
}
[DataContract] public class DriverPackage {
 [DataMember] public string Id,Title,Source,Url,Sha256,Format,RetrievedUtc;
 [DataMember] public long Bytes;
 [DataMember] public List<PackageFile> Files;
 [DataMember] public List<DriverRecord> Drivers;
}
public class PackageMatch {
 public DriverPackage Package;public DriverRecord Driver;public int Rank;
}
[DataContract] public class PackageCatalog {
 [DataMember] public int Schema=1;
 [DataMember] public string CreatedUtc;
 [DataMember] public List<DriverPackage> Packages=new List<DriverPackage>();
 // Graphics driver packages from the Microsoft catalog are 0.5–1.5 GB compressed and up to ~3 GB expanded.
 public const long MaxExpanded=4L*1024*1024*1024,MaxPackage=3L*1024*1024*1024,MaxFile=1024L*1024*1024;
 /// <summary>Package downloads come only from Microsoft's download servers (the DB holds Microsoft Update Catalog packages only).</summary>
 public static readonly string[] Hosts={"catalog.s.download.windowsupdate.com","download.windowsupdate.com"};
 public static bool HashValid(string s){return s!=null&&Regex.IsMatch(s,"^[a-f0-9]{64}$");}
 public static Uri OfficialUrl(string text){Uri u;if(!Uri.TryCreate(text,UriKind.Absolute,out u)||u.Scheme!="https"||u.Port!=443||u.UserInfo.Length!=0||!Hosts.Contains(u.DnsSafeHost,StringComparer.OrdinalIgnoreCase))throw new InvalidDataException("허용되지 않은 패키지 다운로드 주소");return u;}
 public static string Relative(string name){
  if(String.IsNullOrEmpty(name))throw new InvalidDataException("빈 파일 경로");name=name.Replace('\\','/');
  foreach(string part in name.Split('/'))if(part.Length==0||part=="."||part==".."||part.EndsWith(".")||part.EndsWith(" ")||part.IndexOfAny(new[]{':','*','?','"','<','>','|'})>=0||part.Any(c=>c<32)||Regex.IsMatch(part,@"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))throw new InvalidDataException("안전하지 않은 압축 파일 경로");
  if(name.Length>220)throw new InvalidDataException("압축 경로 길이 초과");return name;
 }
 public static bool InstallableClass(string value){return !new[]{"Firmware","Extension","SoftwareComponent"}.Contains(value??"",StringComparer.OrdinalIgnoreCase);}
 public void Validate(){
  if(Schema!=1||Packages==null||Packages.Count>100000)throw new InvalidDataException("패키지 DB 형식 오류");var keys=new HashSet<string>();
  foreach(var p in Packages){if(p==null||!HashValid(p.Sha256)||p.Id!=p.Sha256||!keys.Add(p.Id)||p.Bytes<1||p.Bytes>MaxPackage||(p.Format!="cab"&&p.Format!="zip")||p.Files==null||p.Files.Count==0||p.Files.Count>10000||p.Drivers==null)throw new InvalidDataException("패키지 레코드 오류");OfficialUrl(p.Url);
   var files=new Dictionary<string,PackageFile>(StringComparer.OrdinalIgnoreCase);long total=0;
   foreach(var f in p.Files){string n=Relative(f.Path);if(!HashValid(f.Sha256)||f.Bytes<0||f.Bytes>MaxFile||files.ContainsKey(n))throw new InvalidDataException("패키지 파일 목록 오류");files.Add(n,f);total+=f.Bytes;}if(total>MaxExpanded)throw new InvalidDataException("압축 해제 크기 제한 초과");
   if(!files.Keys.Any(x=>x.EndsWith(".cat",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("서명 카탈로그 없음");
   foreach(var d in p.Drivers){PackageFile f;if(d==null||!files.TryGetValue(Relative(d.Inf),out f)||f.Sha256!=d.Hash||d.Models==null)throw new InvalidDataException("INF와 패키지 해시 불일치");}
  }
 }
 public static PackageCatalog ReadUnvalidated(string path){if(new FileInfo(path).Length>64L*1024*1024)throw new InvalidDataException("DB size limit");using(var f=File.OpenRead(path))return (PackageCatalog)new DataContractJsonSerializer(typeof(PackageCatalog)).ReadObject(f);}
 public static PackageCatalog Load(string path,bool trusted){
  if(new FileInfo(path).Length>64L*1024*1024)throw new InvalidDataException("패키지 DB 크기 초과");
  if(trusted&&DriverCatalog.Fingerprint(path)!=PackageTrust.ManifestSha256)throw new InvalidDataException("드라이버 DB가 이 프로그램과 맞지 않습니다. 새 버전을 예전 폴더에 덮어 풀었다면, ZIP을 새 폴더에 풀어서 Start.cmd를 실행하세요.");
  PackageCatalog c;using(var f=File.OpenRead(path))c=(PackageCatalog)new DataContractJsonSerializer(typeof(PackageCatalog)).ReadObject(f);c.Validate();return c;
 }
 public void Save(string path){string temp=path+".tmp";using(var f=File.Create(temp))new DataContractJsonSerializer(typeof(PackageCatalog)).WriteObject(f,this);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
 // ---------- ID index (built on first use; rebuilt when packages are added) ----------
 // Find() used to score every INF model of every package for every device: with ~100,000 model lines (one Realtek LAN INF lists 9,000 boards)
 // a search took tens of seconds. Only drivers that name one of the device's IDs can score, so those are looked up first; the result is the same.
 Dictionary<string,List<DriverRecord>> byId;Dictionary<string,HashSet<DriverPackage>> byPrefix;List<DriverPackage> indexedList;int indexedSignature;
 /// <summary>How many times an index was built (tests: building once per package list, not once per lookup).</summary>
 internal int IndexBuilds;
 int Signature(){unchecked{int s=Packages.Count;foreach(var p in Packages)s=s*31+(p.Drivers==null?0:p.Drivers.Count)+(p.Id==null?0:p.Id.GetHashCode());return s;}}
 /// <summary>Drop both indexes when the package list was replaced or changed since they were built (each one is then rebuilt on first use).</summary>
 void CheckIndex(){int sig=Signature();if(indexedList!=null&&ReferenceEquals(indexedList,Packages)&&indexedSignature==sig)return;byId=null;byPrefix=null;indexedList=Packages;indexedSignature=sig;}
 Dictionary<string,List<DriverRecord>> IdIndex(){
  lock(this){
   CheckIndex();if(byId!=null)return byId;
   var map=new Dictionary<string,List<DriverRecord>>(StringComparer.Ordinal);
   foreach(var p in Packages)foreach(var d in p.Drivers??new List<DriverRecord>())foreach(var m in d.Models??new List<ModelRecord>())foreach(string raw in m.Ids??new string[0]){
    string id=DriverCatalog.Normalize(raw);if(id.Length==0)continue;List<DriverRecord> list;if(!map.TryGetValue(id,out list))map[id]=list=new List<DriverRecord>();if(list.Count==0||!ReferenceEquals(list[list.Count-1],d))list.Add(d);}
   IndexBuilds++;return byId=map;
  }
 }
 /// <summary>Packages whose INFs name an ID equal to <paramref name="core"/> or starting with core + "&amp;" (a chip on any maker's board).
 /// Cores have at least two parts (PCI\VEN_x&amp;DEV_y, USB\VID_x&amp;PID_y[&amp;MI_z]) or are a whole one-part ID (ACPI\AMDI0030).</summary>
 public HashSet<DriverPackage> PackagesNaming(string core){
  core=DriverCatalog.Normalize(core);
  lock(this){
   CheckIndex();
   if(byPrefix==null){
    var map=new Dictionary<string,HashSet<DriverPackage>>(StringComparer.Ordinal);
    foreach(var p in Packages)foreach(var d in p.Drivers??new List<DriverRecord>())foreach(var m in d.Models??new List<ModelRecord>())foreach(string raw in m.Ids??new string[0]){
     string id=DriverCatalog.Normalize(raw);if(id.Length==0)continue;string[] parts=id.Split('&');
     for(int k=Math.Min(2,parts.Length);k<=parts.Length;k++){string key=String.Join("&",parts,0,k);HashSet<DriverPackage> set;if(!map.TryGetValue(key,out set))map[key]=set=new HashSet<DriverPackage>();set.Add(p);}}
    IndexBuilds++;byPrefix=map;
   }
   HashSet<DriverPackage> hit;return byPrefix.TryGetValue(core,out hit)?new HashSet<DriverPackage>(hit):new HashSet<DriverPackage>();
  }
 }
 public IEnumerable<PackageMatch> Find(string[] hardware,string[] compatible,Version os,string currentVersion,bool missing){
  Version current;bool known=Version.TryParse(currentVersion,out current);
  var found=new List<PackageMatch>();
  var index=IdIndex();var named=new HashSet<DriverRecord>();
  foreach(string raw in (hardware??new string[0]).Concat(compatible??new string[0])){List<DriverRecord> list;if(index.TryGetValue(DriverCatalog.Normalize(raw),out list))named.UnionWith(list);}
  if(named.Count==0)return found;
  foreach(var p in Packages)foreach(var d in p.Drivers){if(!named.Contains(d)||!InstallableClass(d.Class))continue;int rank=d.Models.Select(m=>DriverCatalog.Score(m,hardware,compatible,os)).DefaultIfEmpty(Int32.MaxValue).Min();if(rank==Int32.MaxValue)continue;
   Version version;if(!missing&&(!known||!Version.TryParse(d.DriverVersion,out version)||version<=current))continue;
   found.Add(new PackageMatch{Package=p,Driver=d,Rank=rank});
  }
  return found.GroupBy(x=>x.Driver.Hash+"|"+x.Driver.DriverVersion+"|"+x.Driver.Class).Select(g=>g.OrderBy(x=>x.Rank).ThenBy(x=>x.Package.Bytes).First()).OrderBy(x=>x.Rank).ThenByDescending(x=>DriverCatalog.ParseDate(x.Driver.DriverDate)).ThenByDescending(x=>ParsedVersion(x.Driver.DriverVersion)).ThenBy(x=>x.Package.Bytes);
 }
 static Version ParsedVersion(string s){Version v;return Version.TryParse(s,out v)?v:new Version(0,0);}
}
}
