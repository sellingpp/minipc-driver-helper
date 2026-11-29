using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using System.Text.RegularExpressions;using System.Threading;
namespace SellingPoint {public static class PackageOffline {
 public static string LocalArchive(DriverPackage p,string root){return PackageTransfer.FilePath(root,p.Sha256+"."+p.Format);}
 /// <summary>The pack folder holds this package's archive. A folder that cannot be used (missing, behind a link, unreadable) simply does not have it.</summary>
 public static bool Exists(DriverPackage p,string root){try{return File.Exists(LocalArchive(p,root));}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
 public static string CopyVerified(DriverPackage p,string source,string cache,CancellationToken token){
  token.ThrowIfCancellationRequested();PackageTransfer.VerifyFile(source,p.Sha256,p.Bytes);PackageTransfer.NoLinks(cache);Directory.CreateDirectory(cache);string dest=LocalArchive(p,cache);
  if(String.Equals(Path.GetFullPath(source),Path.GetFullPath(dest),StringComparison.OrdinalIgnoreCase))return source;
  string tmp=dest+"."+Guid.NewGuid().ToString("N")+".part";
  try{using(var input=File.OpenRead(source))using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] b=new byte[65536];int n;while((n=input.Read(b,0,b.Length))>0){token.ThrowIfCancellationRequested();output.Write(b,0,n);}}
   token.ThrowIfCancellationRequested();PackageTransfer.VerifyFile(tmp,p.Sha256,p.Bytes);if(File.Exists(dest))File.Replace(tmp,dest,null);else File.Move(tmp,dest);return dest;
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 /// <summary>Try every local pack root (program offline-pack, USB packs) before cache/download.</summary>
 public static string ResolveAny(DriverPackage p,IEnumerable<string> roots,string cache,bool offline,CancellationToken token,Action<string> progress){
  // A damaged copy on one USB pack (cheap stick, unsafe removal) must not hide a good copy in another pack, the cache, or the download.
  foreach(string root in roots){if(!Exists(p,root))continue;try{return Resolve(p,root,cache,offline,token,progress);}catch(InvalidDataException){progress("손상된 파일을 건너뜁니다 · "+p.Title);}catch(IOException){progress("읽을 수 없는 파일을 건너뜁니다 · "+p.Title);}}
  if(!offline)return PackageTransfer.Download(p,cache,token,progress); // checks the cached copy and re-downloads a damaged one
  return Resolve(p,cache,cache,true,token,progress);
 }
 public static string Resolve(DriverPackage p,string bundled,string cache,bool offline,CancellationToken token,Action<string> progress){
  string source=LocalArchive(p,bundled);
  if(File.Exists(source)){progress("오프라인 팩 검증 · "+p.Title);return CopyVerified(p,source,cache,token);}
  if(offline){source=LocalArchive(p,cache);if(!File.Exists(source))throw new FileNotFoundException("오프라인 팩에 이 드라이버가 없습니다. 인터넷 되는 PC에서 랜팩을 준비하세요: "+p.Title);PackageTransfer.VerifyFile(source,p.Sha256,p.Bytes);token.ThrowIfCancellationRequested();progress("로컬 캐시 검증 · "+p.Title);return source;}
  return PackageTransfer.Download(p,cache,token,progress);
 }
 /// <summary>Copy the network packages of the bundled DB ("인터넷 연결용 드라이버 모음": per chip, newest and broadest) into <paramref name="dest"/>
 /// (the program's offline-pack folder). Used by tools/Make-Distribution.ps1 for a bundle build (not for the public ZIP).</summary>
 public static int BuildPackOnly(string app,string dest,string cache,CancellationToken token,Action<string> progress){
  var db=PackageCatalog.Load(Path.Combine(app,"database","packages.json"),true);var packs=UsbPacks.NetworkPackages(app,db);PackageTransfer.NoLinks(dest);Directory.CreateDirectory(dest);
  int n=0;foreach(var p in packs){token.ThrowIfCancellationRequested();progress((++n)+"/"+packs.Count+" 랜팩 준비 · "+p.Title);string source=Resolve(p,dest,cache,false,token,progress);CopyVerified(p,source,dest,token);}
  // Remove archives that are no longer part of the DB so the pack never ships stale packages.
  var keep=new HashSet<string>(packs.Select(p=>Path.GetFileName(LocalArchive(p,dest))),StringComparer.OrdinalIgnoreCase);
  foreach(string file in Directory.GetFiles(dest))if(!keep.Contains(Path.GetFileName(file))&&(file.EndsWith(".cab",StringComparison.OrdinalIgnoreCase)||file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)))File.Delete(file);
  return packs.Count;
 }
}}
