using System;using System.Collections.Generic;using System.IO;using System.IO.Compression;using System.Linq;using System.Runtime.Serialization;using System.Runtime.Serialization.Json;using System.Text;using System.Text.RegularExpressions;
namespace SellingPoint {
[DataContract] public class DiagnosticDevice {
 [DataMember] public int Number,ProblemCode;
 [DataMember] public string Class,DriverVersion,DriverInf,DriverProvider;
 [DataMember] public string[] HardwareIds,CompatibleIds;
 /// <summary>v0.36: how Windows chose the installed driver (date "yyyy-MM-dd", the driver's own INF name, the chip ID it matched, rank). Null in older files.
 /// The INF name also tells which driver a device uses whose own ID is left out (software devices).</summary>
 [DataMember] public string DriverDate,OriginalInf,MatchingId;
 [DataMember] public int? DriverRank;
}
[DataContract] public class DiagnosticReport {
 [DataMember] public int Schema=1;
 [DataMember] public string AppVersion=Diagnostics.AppVersionText,CreatedUtc,WindowsVersion,Architecture,Manufacturer,Model,Processor,RegisteredModel,PackageDbSha256;
 [DataMember] public List<DiagnosticDevice> Devices=new List<DiagnosticDevice>();
}
public static class Diagnostics {
 public const string AppVersionText="0.36";
 /// <summary>Firmware placeholder instead of a real maker/model ("To be filled by O.E.M.", "Default string", "System manufacturer", ODM "Vendor"/"Quanta" …): use the mainboard's name instead.</summary>
 public static bool PlaceholderName(string value){string v=(value??"").Trim();return v.Length==0||System.Text.RegularExpressions.Regex.IsMatch(v,@"to be filled|default string|system (manufacturer|product name)|^o\.?e\.?m\.?$|^none$|not applicable|vendor|quanta|unknown|^x+$|^0+$",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);}
 public static string SafeId(string value){
  string s=(value??"").Trim().ToUpperInvariant();string[] parts=s.Split('\\');if(parts.Length<2)return null;s=parts[0]+"\\"+parts[1];
  // Only standard model-level identifiers; never include device instance suffixes, Bluetooth/MAC IDs or storage identifiers.
  // ACP\… (devices under AMD's audio co-processor: Bluetooth audio, digital microphone) and INTELAUDIO\… (devices under Intel Smart Sound) are
  // chip IDs of the same kind as PCI/HDAUDIO ones. They were missing here until v0.33, so those devices dropped out of every model export
  // and out of the device lists saved to USB — the firebat F1's two ACP audio devices never reached the driver DB for that reason.
  if(Regex.IsMatch(s,@"^(PCI\\VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(?:&(?:SUBSYS_[0-9A-F]{8}|REV_[0-9A-F]{2}|CC_[0-9A-F]{4,6}))*|(?:USB|HID)\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}(?:&(?:REV_[0-9A-F]{4}|MI_[0-9A-F]{2}|COL[0-9A-F]{2}))*|HDAUDIO\\FUNC_[0-9A-F]{2}&VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(?:&(?:SUBSYS_[0-9A-F]{8}|REV_[0-9A-F]{4}))*|ACPI\\(?:[A-Z]{3}[0-9A-F]{4}|[A-Z]{4}[0-9A-F]{4}|VEN_[A-Z0-9]{3,4}&DEV_[A-Z0-9]{4})|ACP\\DEVTYPE_[0-9A-F]{4}&DEVREV_[0-9A-F]{4}&VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(?:&(?:SUBSYS_[0-9A-F]{8}|REV_[0-9A-F]{2}))*|INTELAUDIO\\(?:FUNC_[0-9A-F]{2}|CTLR_DEV_[0-9A-F]{4}|DSP_CTLR_DEV_[0-9A-F]{4})&VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(?:&(?:SUBSYS_[0-9A-F]{8}|REV_[0-9A-F]{4}))*)$"))return s;
  return null;
 }
 /// <summary>The ID a driver was matched by: a model-level ID, or a bare class code ("PCI\CC_0300", "USB\CLASS_E0&SUBCLASS_01&PROT_01", "HDAUDIO\FUNC_01"). Anything else is left out.</summary>
 public static string SafeMatch(string id){string s=SafeId(id);if(s!=null)return s;s=(id??"").Trim().ToUpperInvariant();return Regex.IsMatch(s,@"^(PCI\\CC_[0-9A-F]{4,6}|USB\\CLASS_[0-9A-F]{2}(?:&SUBCLASS_[0-9A-F]{2})?(?:&PROT_[0-9A-F]{2})?|HDAUDIO\\FUNC_[0-9A-F]{2})$")?s:null;}
 /// <summary>The part people know a CPU by: "Core Ultra 7 155H", "Ryzen 5 5625U", "N150".</summary>
 public static string ShortProcessor(string name){
  string s=Regex.Replace(name??"",@"\((?:R|TM|C)\)|®|™"," ",RegexOptions.IgnoreCase);
  s=Regex.Replace(s,@"\s*@.*$|\s+(?:with|w/)\s.*$|\b\d+(?:st|nd|rd|th) Gen\b|\b(?:Intel|AMD|CPU|Processor|Genuine)\b|\b\w+-Core\b"," ",RegexOptions.IgnoreCase);
  s=Regex.Replace(s,@"\s+"," ").Trim();return s.Length>32?s.Substring(0,32).Trim():s;
 }
 public static string[] SafeIds(string[] ids){return (ids??new string[0]).Select(SafeId).Where(x=>x!=null).Distinct().ToArray();}
 static readonly string[] ExternalClasses={"","HIDClass","Keyboard","Mouse","DiskDrive","SCSIAdapter","WPD","Printer","USB","USBDevice","Volume","CDROM"};
 static string UsbKey(string id){var m=Regex.Match(id??"",@"^USB\\(VID_[0-9A-F]{4}&PID_[0-9A-F]{4})",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);return m.Success?m.Groups[1].Value.ToUpperInvariant():null;}
 /// <summary>Model-level IDs for a mini-PC profile: safe IDs without external peripherals (HID receivers, USB storage). A USB VID&PID is kept only
 /// when one of its functions has an internal class such as Bluetooth (the composite parent then stays with it).</summary>
 public static string[] ModelIds(IEnumerable<DiagnosticDevice> devices){
  var list=(devices??new DiagnosticDevice[0]).ToList();
  var internalUsb=new HashSet<string>(list.Where(d=>!ExternalClasses.Contains(d.Class??"",StringComparer.OrdinalIgnoreCase)).SelectMany(d=>d.HardwareIds??new string[0]).Select(UsbKey).Where(k=>k!=null),StringComparer.OrdinalIgnoreCase);
  return SafeIds(list.SelectMany(d=>d.HardwareIds??new string[0]).ToArray()).Where(id=>!id.StartsWith("HID\\",StringComparison.OrdinalIgnoreCase)&&!(id.StartsWith("USB\\",StringComparison.OrdinalIgnoreCase)&&!internalUsb.Contains(UsbKey(id)??""))).ToArray();
 }
 public static string Redact(string value,string user,string machine,string profile){
  string s=value??"";
  s=Regex.Replace(s,@"\b(?:PCI|USB|HID|SWD|BTHENUM|BTHLEDEVICE|SCSI|STORAGE|DISPLAY|ACPI)\\[^\s\r\n]+","[장치 경로 가림]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  s=Regex.Replace(s,@"(?i)(?:[a-z]:\\|\\\\)[^\r\n]*","[파일 경로 가림]");
  foreach(var secret in new[]{profile,user,machine}.Where(x=>!String.IsNullOrEmpty(x)).OrderByDescending(x=>x.Length))s=Regex.Replace(s,Regex.Escape(secret),"[가림]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  s=Regex.Replace(s,@"(?i)https?://[^\s]+","[주소 가림]");
  s=Regex.Replace(s,@"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}","[이메일 가림]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  s=Regex.Replace(s,@"\b(?:\d{1,3}\.){3}\d{1,3}\b","[IP 또는 점 숫자 가림]");
  s=Regex.Replace(s,@"\b[0-9a-f]{2}(?:[:-][0-9a-f]{2}){5}\b","[MAC 가림]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  s=Regex.Replace(s,@"(?i)\b(?:serial(?:number)?|일련번호|컴퓨터 이름|user(?:name)?)\s*[:=][^\r\n]*","[식별 정보 가림]");
  return s;
 }
 public static string Json(DiagnosticReport report){using(var s=new MemoryStream()){new DataContractJsonSerializer(typeof(DiagnosticReport)).WriteObject(s,report);return Encoding.UTF8.GetString(s.ToArray());}}
 public static void Save(string path,DiagnosticReport report,string redactedLog){
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{using(var z=ZipFile.Open(temp,ZipArchiveMode.Create)){
   Write(z,"devices.json",Json(report));
   if(!String.IsNullOrEmpty(report.RegisteredModel)){var profile=new MiniPcProfile{Model=report.RegisteredModel,HardwareIds=ModelIds(report.Devices)};if(profile.HardwareIds.Length>0){profile.Validate();Write(z,"mini-pc-profile.json",Encoding.UTF8.GetString(PackageFeed.Write(profile)));}}if(redactedLog!=null)Write(z,"session-redacted.log",redactedLog);
   Write(z,"README-KO.txt","사용자가 직접 저장한 드라이버 진단 자료입니다. 자동 전송되지 않았습니다.\r\n포함: 앱/Windows 버전, PC 제조사/모델, CPU 이름, 장치 분류/문제 코드, 현재 드라이버 버전/날짜/INF/공급자, 필터링한 하드웨어/호환 ID"+(redactedLog!=null?", 이번 실행 로그":"")+".\r\n제외: 장치 이름, 전체 장치 인스턴스 ID, PC/사용자 이름 필드, BIOS/디스크 일련번호, IP/MAC 목록, 드라이버 바이너리, Windows 이벤트 로그"+(redactedLog!=null?".\r\n자유 형식 로그는 자동 가림을 적용했지만 완전한 익명화를 보장하지 않습니다. 전달 전에 확인하세요":", 작업 기록")+".\r\n정보가 없는 항목은 비어 있거나 확인 불가일 수 있습니다.\r\n");
  }if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
 }
 // ---------- maintainer check data ----------
 // Full, unredacted records of one run (all hardware IDs, the plan, the logs) for the maintainer's own test PCs. The menu entry asks for the
 // maintainer's password first, so a subscriber does not create such a file by accident. The file is only saved on this PC; nothing is sent.
 // The password is not a secret store: the program is open source and the data already sits on the PC it describes.
 const string MaintainerKeyHash="c20677fe128b5d501c88a32ab2eb1127510be46686ca9b37d687ae8b34e56b94";
 public static bool MaintainerKey(string typed){
  if(String.IsNullOrEmpty(typed))return false;
  using(var h=System.Security.Cryptography.SHA256.Create())return String.Equals(BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("SellingPointDriverHelper/maintainer-check/"+typed))).Replace("-","").ToLowerInvariant(),MaintainerKeyHash,StringComparison.Ordinal);
 }
 /// <summary>ZIP with the given texts (entry name → content) and, under files/, the last <paramref name="maxFileBytes"/> of each existing file. Files that cannot be read are skipped.</summary>
 public static void SaveMaintainer(string path,IList<KeyValuePair<string,string>> texts,IEnumerable<string> files,long maxFileBytes){
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{using(var z=ZipFile.Open(temp,ZipArchiveMode.Create)){
   Write(z,"README-KO.txt","제작자 점검 자료입니다. 가림 처리를 하지 않았습니다(장치 인스턴스 ID, 파일 경로, PC·사용자 이름이 들어 있을 수 있음).\r\n이 PC에만 저장했고 어디로도 보내지 않았습니다. 다른 사람에게 주거나 인터넷에 올리지 마세요.\r\n");
   foreach(var t in texts??new KeyValuePair<string,string>[0])Write(z,t.Key,t.Value??"");
   var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string f in files??new string[0]){
    byte[] data=null;
    try{if(String.IsNullOrEmpty(f)||!File.Exists(f)||!used.Add(Path.GetFileName(f)))continue;
     using(var s=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){if(s.Length>maxFileBytes)s.Seek(-maxFileBytes,SeekOrigin.End);using(var m=new MemoryStream()){s.CopyTo(m);data=m.ToArray();}}
    }catch(IOException){}catch(UnauthorizedAccessException){}
    if(data!=null)using(var o=z.CreateEntry("files/"+Path.GetFileName(f)).Open())o.Write(data,0,data.Length);
   }
  }if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
 }
 static void Write(ZipArchive z,string name,string text){using(var w=new StreamWriter(z.CreateEntry(name).Open(),new UTF8Encoding(false)))w.Write(text);}
}
}
