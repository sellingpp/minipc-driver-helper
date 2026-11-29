using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
namespace SellingPoint {
[DataContract] public class RepositoryPackage {
 [DataMember] public string Id,Title,Provider,Version,Date,Class,Architecture,Products,Models,Source,RetrievedUtc,SourceSha256,Validation;
 [DataMember] public string[] HardwareIds;
 public string OfficialUrl {get {Guid id;if(!Guid.TryParse(Id,out id))throw new InvalidDataException("Invalid update ID");return "https://www.catalog.update.microsoft.com/ScopedViewInline.aspx?updateid="+id.ToString();}}
}
[DataContract] public class Repository {
 [DataMember] public int Schema;
 [DataMember] public string CreatedUtc;
 [DataMember] public List<RepositoryPackage> Packages;
 Dictionary<string,List<RepositoryPackage>> index;
 public int UniqueIds {get{return index.Count;}}
 public static Repository Load(string file) {
  if(new FileInfo(file).Length>64L*1024*1024)throw new InvalidDataException("DB 최대 크기 64 MB 초과");
  Repository r;using(var f=File.OpenRead(file))r=(Repository)new DataContractJsonSerializer(typeof(Repository)).ReadObject(f);
  if(r==null||r.Schema!=1||r.Packages==null||r.Packages.Count>100000)throw new InvalidDataException("지원하지 않는 DB 형식");
  r.index=new Dictionary<string,List<RepositoryPackage>>(StringComparer.OrdinalIgnoreCase);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var p in r.Packages){Guid g;
   if(p==null||!Guid.TryParse(p.Id,out g)||!seen.Add(g.ToString())||p.HardwareIds==null||p.HardwareIds.Length>100000||p.Architecture!="AMD64"||p.Validation!="metadata-only")throw new InvalidDataException("잘못된 DB 레코드");
   if((p.Title+" "+p.Class).ToLowerInvariant().Split(' ').Any(x=>x.Contains("firmware")||x.Contains("bios")||x.Contains("uefi")))throw new InvalidDataException("펌웨어 DB 항목 제외 필요");
   foreach(string id in p.HardwareIds){if(String.IsNullOrWhiteSpace(id)||id.Length>1024||!id.Contains("\\"))throw new InvalidDataException("잘못된 하드웨어 ID");string key=DriverCatalog.Normalize(id);List<RepositoryPackage> list;if(!r.index.TryGetValue(key,out list)){list=new List<RepositoryPackage>();r.index[key]=list;}if(!list.Contains(p))list.Add(p);}
  }return r;
 }
 public IEnumerable<RepositoryPackage> Find(string[] hardware){var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(string id in hardware??new string[0]){List<RepositoryPackage> rows;if(index.TryGetValue(DriverCatalog.Normalize(id),out rows))foreach(var p in rows)if(seen.Add(p.Id))yield return p;}}
}
}
