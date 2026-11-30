using System;using System.Collections.Generic;using System.IO;using System.IO.Compression;using System.Linq;using System.Net;using System.Text;using System.Threading;
namespace SellingPoint {
public static class PackageTransfer {
 // A link (symbolic link or junction/mount point) inside a path could send extraction or cleanup somewhere else, so such paths are refused.
 // Other reparse points are not links: OneDrive marks the folders and files it syncs (Desktop, Documents) with cloud reparse tags, and the program
 // must work when it was extracted there. On Windows the reparse tag decides; elsewhere (engine tests under Mono) any reparse point is a link.
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
 struct FindData {public uint Attributes;public uint CreatedLow,CreatedHigh,AccessedLow,AccessedHigh,WrittenLow,WrittenHigh;public uint SizeHigh,SizeLow,ReparseTag,Reserved1;
  [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
  [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=14)] public string ShortName;}
 [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true,ExactSpelling=true)] static extern IntPtr FindFirstFileW(string name,out FindData data);
 [System.Runtime.InteropServices.DllImport("kernel32.dll",ExactSpelling=true)] static extern bool FindClose(IntPtr handle);
 const uint TagSymlink=0xA000000C,TagMountPoint=0xA0000003;
 /// <summary>Reparse tag → is it a link? Symbolic links and junctions/mount points are; cloud-file (OneDrive), dedup, WIM and other tags are not.</summary>
 /// <summary>WIN32_FIND_DATAW must be 592 bytes with dwReserved0 (the reparse tag) at offset 36; checked by the self-test on every build.</summary>
 public static bool LayoutOk(){return System.Runtime.InteropServices.Marshal.SizeOf(typeof(FindData))==592&&(int)System.Runtime.InteropServices.Marshal.OffsetOf(typeof(FindData),"ReparseTag")==36&&(int)System.Runtime.InteropServices.Marshal.OffsetOf(typeof(FindData),"Name")==44;}
 public static bool LinkTag(uint tag){return tag==TagSymlink||tag==TagMountPoint;}
 public static bool IsLink(string path){
  if((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0)return false;
  if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return true;
  FindData data;IntPtr handle=FindFirstFileW(path.TrimEnd(Path.DirectorySeparatorChar),out data);
  if(handle==new IntPtr(-1))return true; // cannot tell: refuse
  FindClose(handle);return LinkTag(data.ReparseTag);
 }
 public static void NoLinks(string path){for(string p=Path.GetFullPath(path);!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p)){if((Directory.Exists(p)||File.Exists(p))&&IsLink(p))throw new IOException("링크(바로 가기 폴더)로 연결된 경로는 사용할 수 없습니다: "+p);}}
 public const string Agent="SellingPointDriverHelper/0.33";
 /// <summary>
 /// Download <paramref name="uri"/> into <paramref name="part"/>, continuing a partial file with an HTTP Range request instead of starting over
 /// (packages are up to 3 GB; one Wi-Fi or phone-tether stall must not throw the download away). Up to 4 attempts with a pause in between.
 /// <paramref name="exact"/>: required size, or -1; <paramref name="max"/>: size limit. The caller checks the hash of the finished file and deletes it on a mismatch,
 /// so a wrong partial file can never be used. A cancelled download keeps its partial file for the next run (old ones are pruned with the cache).
 /// </summary>
 public static void FetchPart(Uri uri,string part,long exact,long max,string agent,int timeoutMs,CancellationToken token,Action<long,long> progress){
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
  for(int attempt=1;;attempt++){
   token.ThrowIfCancellationRequested();
   try{
    long have=File.Exists(part)?new FileInfo(part).Length:0;
    if(have>max||(exact>=0&&have>exact)){File.Delete(part);have=0;}
    if(exact>=0&&have==exact&&have>0)return;
    var request=(HttpWebRequest)WebRequest.Create(uri);request.AllowAutoRedirect=false;request.Timeout=timeoutMs;request.ReadWriteTimeout=timeoutMs;request.UserAgent=agent;if(have>0)request.AddRange(have);
    using(token.Register(()=>request.Abort()))using(var response=(HttpWebResponse)request.GetResponse()){
     long total;
     if(response.StatusCode==HttpStatusCode.PartialContent&&have>0){total=RangeTotal(response.Headers["Content-Range"],have);if(total<0)throw new IOException("이어받기 응답을 읽을 수 없습니다");}
     else if(response.StatusCode==HttpStatusCode.OK){if(have>0){File.Delete(part);have=0;}total=response.ContentLength;}
     else throw new FinalException("HTTP "+(int)response.StatusCode);
     if(exact>=0&&total>=0&&total!=exact)throw new InvalidDataException("공식 패키지 크기가 DB와 다릅니다.");
     if(total>max)throw new InvalidDataException("크기 제한 초과 ("+(total/1048576)+" MB)");
     using(var input=response.GetResponseStream())using(var output=new FileStream(part,have>0?FileMode.Append:FileMode.Create,FileAccess.Write,FileShare.None)){
      var buffer=new byte[1<<18];int n;long done=have;DateTime shown=DateTime.MinValue;
      while((n=input.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();done+=n;if(done>max||(exact>=0&&done>exact))throw new InvalidDataException("패키지 크기 초과");output.Write(buffer,0,n);
       if(progress!=null&&(DateTime.UtcNow-shown).TotalMilliseconds>500){progress(done,exact>=0?exact:total);shown=DateTime.UtcNow;}}
      long want=exact>=0?exact:total;if(want>=0&&done!=want)throw new IOException("다운로드가 중간에 끊겼습니다");
     }
    }
    return;
   }catch(Exception ex){
    token.ThrowIfCancellationRequested();
    var web=ex as WebException;var bad=web!=null?web.Response as HttpWebResponse:null;
    if(bad!=null&&(int)bad.StatusCode==416&&File.Exists(part)){File.Delete(part);if(attempt<4)continue;} // our partial file does not fit: start over
    if(ex is InvalidDataException){try{if(File.Exists(part))File.Delete(part);}catch{}throw;}
    // Not worth repeating: the server said no (404, 403, a redirect), or the disk is full or not writable. Timeouts, dropped connections, 5xx, 408 and 429 are tried again.
    int code=bad!=null?(int)bad.StatusCode:0;
    if(ex is FinalException||ex is UnauthorizedAccessException||(code>=300&&code<500&&code!=408&&code!=429&&code!=416)||(web==null&&ex is IOException&&DiskFull(ex)))throw;
    if(attempt>=4)throw;
    if(token.WaitHandle.WaitOne(2000*attempt))token.ThrowIfCancellationRequested();
   }
  }
 }
 sealed class FinalException:IOException{public FinalException(string m):base(m){}}
 static bool DiskFull(Exception ex){int hr=System.Runtime.InteropServices.Marshal.GetHRForException(ex)&0xFFFF;return hr==112||hr==39;} // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
 /// <summary>Total size from "bytes START-END/TOTAL" when START is the offset asked for; -1 otherwise.</summary>
 public static long RangeTotal(string contentRange,long start){
  var m=System.Text.RegularExpressions.Regex.Match(contentRange??"",@"^\s*bytes\s+(\d+)-(\d+)/(\d+)\s*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);long s,e,total;
  return m.Success&&Int64.TryParse(m.Groups[1].Value,out s)&&Int64.TryParse(m.Groups[2].Value,out e)&&Int64.TryParse(m.Groups[3].Value,out total)&&s==start&&e==total-1?total:-1;
 }
 public static string FilePath(string root,string relative){string p=Path.GetFullPath(Path.Combine(root,PackageCatalog.Relative(relative).Replace('/',Path.DirectorySeparatorChar)));string prefix=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("폴더 밖 경로");NoLinks(p);return p;}
 public static void VerifyFile(string file,string hash,long bytes){NoLinks(file);if(!File.Exists(file)||new FileInfo(file).Length!=bytes||DriverCatalog.Fingerprint(file)!=hash)throw new InvalidDataException("다운로드/패키지 파일 검증 실패: "+Path.GetFileName(file));}
 public static string Download(DriverPackage p,string cache,CancellationToken token,Action<string> progress){
  token.ThrowIfCancellationRequested();NoLinks(cache);Directory.CreateDirectory(cache);string file=FilePath(cache,p.Sha256+"."+p.Format);
  if(File.Exists(file)){try{VerifyFile(file,p.Sha256,p.Bytes);progress("캐시에서 패키지 확인: "+p.Title);return file;}catch(InvalidDataException){File.Delete(file);progress("손상된 캐시를 다시 받습니다: "+p.Title);}}
  string tmp=file+".part";Uri uri=PackageCatalog.OfficialUrl(p.Url);
  FetchPart(uri,tmp,p.Bytes,p.Bytes,Agent,30000,token,(done,total)=>progress("다운로드 "+(done*100/Math.Max(1,p.Bytes))+"% · "+p.Title));
  token.ThrowIfCancellationRequested();
  try{VerifyFile(tmp,p.Sha256,p.Bytes);}catch(InvalidDataException){try{File.Delete(tmp);}catch{}throw;}
  File.Move(tmp,file);return file;
 }
 public static void VerifyTree(DriverPackage p,string root){NoLinks(root);var actual=Directory.GetFiles(root,"*",SearchOption.AllDirectories);if(actual.Length!=p.Files.Count)throw new InvalidDataException("압축 해제 파일 수 불일치");foreach(var f in p.Files)VerifyFile(FilePath(root,f.Path),f.Sha256,f.Bytes);}
 public static void CheckCab(DriverPackage p,string file){
  using(var stream=File.OpenRead(file))using(var b=new BinaryReader(stream)){
   if(Encoding.ASCII.GetString(b.ReadBytes(4))!="MSCF")throw new InvalidDataException("CAB 헤더 오류");stream.Position=16;uint offset=b.ReadUInt32();stream.Position=28;int count=b.ReadUInt16();int flags=b.ReadUInt16();if((flags&3)!=0||count!=p.Files.Count||offset>=stream.Length)throw new InvalidDataException("분할 CAB 또는 파일 수 불일치");
   stream.Position=offset;var files=p.Files.ToDictionary(f=>PackageCatalog.Relative(f.Path),StringComparer.OrdinalIgnoreCase);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   for(int i=0;i<count;i++){uint bytes=b.ReadUInt32();b.ReadUInt32();ushort folder=b.ReadUInt16();b.ReadUInt16();b.ReadUInt16();ushort attributes=b.ReadUInt16();if(folder>=0xFFFD)throw new InvalidDataException("분할 CAB 파일");var name=new List<byte>();byte v;while((v=b.ReadByte())!=0){name.Add(v);if(name.Count>1024)throw new InvalidDataException("CAB 이름 길이 초과");}string key=PackageCatalog.Relative(((attributes&128)!=0?Encoding.UTF8:Encoding.GetEncoding(1252)).GetString(name.ToArray()));PackageFile f;if(!seen.Add(key)||!files.TryGetValue(key,out f)||f.Bytes!=bytes)throw new InvalidDataException("CAB 파일 목록 불일치");}
  }
 }
 public static void ExtractZip(DriverPackage p,string file,string root,CancellationToken token){
  var expected=p.Files.ToDictionary(f=>PackageCatalog.Relative(f.Path),StringComparer.OrdinalIgnoreCase);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  using(var zip=ZipFile.OpenRead(file)){
   foreach(var e in zip.Entries){token.ThrowIfCancellationRequested();if(e.FullName.EndsWith("/")){PackageCatalog.Relative(e.FullName.TrimEnd('/'));continue;}string key=PackageCatalog.Relative(e.FullName);PackageFile f;if(!seen.Add(key)||!expected.TryGetValue(key,out f)||f.Bytes!=e.Length||((e.ExternalAttributes>>16)&0xF000)==0xA000)throw new InvalidDataException("ZIP 파일 목록/링크 불일치");string path=FilePath(root,key);Directory.CreateDirectory(Path.GetDirectoryName(path));using(var input=e.Open())using(var output=new FileStream(path,FileMode.CreateNew)){var buffer=new byte[65536];long total=0;int n;while((n=input.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();total+=n;if(total>f.Bytes)throw new InvalidDataException("ZIP 크기 초과");output.Write(buffer,0,n);}}VerifyFile(path,f.Sha256,f.Bytes);}
  }
  if(seen.Count!=expected.Count)throw new InvalidDataException("ZIP 파일 누락");
 }
}
}
