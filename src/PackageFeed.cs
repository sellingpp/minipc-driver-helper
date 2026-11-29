using System;using System.IO;using System.Net;using System.Runtime.Serialization;using System.Runtime.Serialization.Json;using System.Security.Cryptography;using System.Text;using System.Threading;using System.Linq;
namespace SellingPoint {
[DataContract] public class FeedProfile {
 [DataMember] public int Schema=1;
 [DataMember] public string Name,Url,PublicKey;
 public void Validate(){Uri u;if(Schema!=1||String.IsNullOrWhiteSpace(Name)||Name.Length>120||!Uri.TryCreate(Url,UriKind.Absolute,out u)||u.Scheme!="https"||u.Port!=443||u.UserInfo.Length!=0||u.Fragment.Length!=0)throw new InvalidDataException("갱신 주소는 HTTPS여야 합니다.");if(PublicKey==null||PublicKey.Length>8192||PublicKey.Contains("<D>"))throw new InvalidDataException("공개키 형식 오류");using(var rsa=new RSACryptoServiceProvider()){rsa.PersistKeyInCsp=false;rsa.FromXmlString(PublicKey);if(rsa.KeySize<2048)throw new InvalidDataException("RSA 2048비트 이상 공개키가 필요합니다.");}}
}
[DataContract] public class FeedEnvelope {[DataMember] public string Payload,Signature;}
[DataContract] public class FeedPayload {
 [DataMember] public int Schema=1;
 [DataMember] public long Sequence;
 [DataMember] public string PublishedUtc,ExpiresUtc;
 [DataMember] public PackageCatalog Catalog;
}
public static class PackageFeed {
 internal static Func<string,CancellationToken,byte[]> Downloader=Fetch;
 public const int MaxBytes=48*1024*1024;
 // Tolerates a UTF-8 BOM (files saved by Notepad/PowerShell); the bytes themselves are verified/hashed before this point where it matters.
 public static T Read<T>(byte[] bytes){int skip=bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF?3:0;using(var s=new MemoryStream(bytes,skip,bytes.Length-skip))return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(s);}
 public static byte[] Write<T>(T data){using(var s=new MemoryStream()){new DataContractJsonSerializer(typeof(T)).WriteObject(s,data);return s.ToArray();}}
 public static byte[] ReadFile(string path,int max){PackageTransfer.NoLinks(path);if(new FileInfo(path).Length>max)throw new InvalidDataException("갱신 파일 크기 초과");return File.ReadAllBytes(path);}
 public static FeedPayload Verify(byte[] bytes,FeedProfile profile,long minimum,bool fresh){
  profile.Validate();if(bytes.Length>MaxBytes)throw new InvalidDataException("갱신 파일 크기 초과");var envelope=Read<FeedEnvelope>(bytes);if(envelope==null||envelope.Payload==null||envelope.Signature==null)throw new InvalidDataException("서명 문서 형식 오류");
  byte[] payload=Convert.FromBase64String(envelope.Payload),signature=Convert.FromBase64String(envelope.Signature);
  using(var rsa=new RSACryptoServiceProvider()){rsa.PersistKeyInCsp=false;rsa.FromXmlString(profile.PublicKey);if(!rsa.VerifyData(payload,CryptoConfig.MapNameToOID("SHA256"),signature))throw new InvalidDataException("DB 전자서명 검증 실패");}
  var value=Read<FeedPayload>(payload);DateTimeOffset published,expires;
  if(value==null||value.Schema!=1||value.Sequence<1||value.Sequence<minimum||!DateTimeOffset.TryParse(value.PublishedUtc,out published)||!DateTimeOffset.TryParse(value.ExpiresUtc,out expires)||expires<=published||published>DateTimeOffset.UtcNow.AddDays(1)||(fresh&&expires<=DateTimeOffset.UtcNow)||value.Catalog==null)throw new InvalidDataException("DB 순서/유효기간 오류");
  value.Catalog.Validate();return value;
 }
 public static void AtomicWrite(string path,byte[] bytes){PackageTransfer.NoLinks(path);Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temp,bytes);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}}
 public static byte[] Fetch(string url,CancellationToken token){
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;var request=(HttpWebRequest)WebRequest.Create(url);request.AllowAutoRedirect=false;request.Timeout=15000;request.ReadWriteTimeout=15000;request.UserAgent=PackageTransfer.Agent;
  try{using(token.Register(()=>request.Abort()))using(var response=(HttpWebResponse)request.GetResponse()){
   if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>MaxBytes)throw new IOException("DB 응답/크기 오류");using(var input=response.GetResponseStream())using(var output=new MemoryStream()){var buffer=new byte[65536];int n;while((n=input.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();if(output.Length+n>MaxBytes)throw new InvalidDataException("DB 크기 초과");output.Write(buffer,0,n);}return output.ToArray();}
  }}catch(WebException){token.ThrowIfCancellationRequested();throw;}
 }
 public static string CachePath(string root,FeedProfile profile){using(var hash=SHA256.Create())return Path.Combine(root,BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(profile.Url+"\n"+profile.PublicKey))).Replace("-","").ToLowerInvariant()+".feed.json");}
 public static PackageCatalog Load(string app,string state,bool refresh,CancellationToken token,Action<string> log,out string summary){
  string config=Path.Combine(state,"update-source.json");if(!File.Exists(config)){summary="DB 자동 갱신 미연결 · 기본 DB";return PackageCatalog.Load(Path.Combine(app,"database","packages.json"),true);}
  var profile=Read<FeedProfile>(ReadFile(config,16384));profile.Validate();string cache=CachePath(state,profile);FeedPayload current=null;
  if(File.Exists(cache)){try{current=Verify(ReadFile(cache,MaxBytes),profile,1,false);}catch(Exception e){log("저장 DB 검증 실패: "+e.Message);}}
  string failure=null;
  if(refresh){try{byte[] data=Downloader(profile.Url,token);var next=Verify(data,profile,current==null?1:current.Sequence,true);
    if(current!=null&&next.Sequence==current.Sequence&&!Write(next).SequenceEqual(Write(current)))throw new InvalidDataException("같은 DB 번호의 내용이 변경되었습니다.");
    token.ThrowIfCancellationRequested();if(current!=null)AtomicWrite(cache+".history-"+current.Sequence+".json",ReadFile(cache,MaxBytes));AtomicWrite(cache,data);AtomicWrite(cache+".history-"+next.Sequence+".json",data);current=next;log("서명된 DB 확인: "+profile.Name+" #"+next.Sequence);
   }catch(OperationCanceledException){throw;}catch(Exception e){failure=e.Message;log("DB 갱신 실패, 기존 검증 DB 사용: "+failure);}}
  if(current==null){summary="갱신 DB 사용 불가 · 기본 DB ("+(failure??"아직 받지 않음")+")";return PackageCatalog.Load(Path.Combine(app,"database","packages.json"),true);}
  summary=profile.Name+" DB #"+current.Sequence+" · "+current.PublishedUtc+(failure==null?"":" · 갱신 실패, 저장본 사용");DateTimeOffset until;if(DateTimeOffset.TryParse(current.ExpiresUtc,out until)&&until<DateTimeOffset.UtcNow)summary+=" · 유효기간 경과, 최신 확인 필요";return current.Catalog;
 }
 public static void BuildCatalog(string source,string raw,string output){
  var db=PackageCatalog.ReadUnvalidated(source);foreach(var p in db.Packages){p.Drivers.Clear();foreach(var f in p.Files.Where(x=>x.Path.EndsWith(".inf",StringComparison.OrdinalIgnoreCase))){string file=PackageTransfer.FilePath(Path.Combine(raw,p.Sha256),f.Path);PackageTransfer.VerifyFile(file,f.Sha256,f.Bytes);p.Drivers.Add(DriverCatalog.Parse(File.ReadAllText(file),f.Path,f.Sha256));}}
  db.Validate();db.Save(output);
 }
}
}
