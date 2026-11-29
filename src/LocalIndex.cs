// Fast pre-filter for driver folders on USB sticks, backups and the previous Windows installation (Windows.old).
// Asking Windows (SetupAPI) to rank every folder for every device costs one driver-list build per folder and device; a driver store
// copy has hundreds of folders. An INF can only match a device when its text names one of the device's IDs, so the INF text is read
// once and only folders whose INFs mention the device's own model ID (PCI VEN&DEV, USB VID&PID, ACPI ID, HD Audio VEN&DEV …) are
// handed to Windows. Folders that match only a class code (PCI\CC_0300 …) are never needed: such drivers are not chosen automatically.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SellingPoint {
public static class LocalIndex {
 const long MaxInf=32L*1024*1024;
 /// <summary>Upper-case search keys naming the device model: VEN_xxxx&amp;DEV_yyyy, VID_xxxx&amp;PID_yyyy, the ACPI ID in both spellings, SUBSYS-less HD Audio IDs.</summary>
 public static List<string> Keys(Device d){
  var keys=new HashSet<string>(StringComparer.Ordinal);var hardware=new HashSet<string>((d.HardwareIds??new string[0]).Select(DriverCatalog.Normalize),StringComparer.Ordinal);
  foreach(string raw in (d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0])){
   string id=DriverCatalog.Normalize(raw);Match m;
   if((m=Regex.Match(id,@"(VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4})")).Success&&(id.StartsWith("PCI\\")||id.StartsWith("HDAUDIO\\")||id.StartsWith("INTELAUDIO\\")))keys.Add(m.Groups[1].Value);
   else if((m=Regex.Match(id,@"^(?:USB|HID|SD)\\(VID_[0-9A-F]{4}&PID_[0-9A-F]{4})")).Success)keys.Add(m.Groups[1].Value);
   // ACPI IDs come in two spellings (ACPI\AMDI0100 and ACPI\VEN_AMDI&DEV_0100; vendor part letters or digits, e.g. 80860F14); an INF may use either.
   else if((m=Regex.Match(id,@"^ACPI\\([A-Z0-9]{3,4})([0-9A-F]{4})$")).Success){keys.Add(m.Groups[1].Value+m.Groups[2].Value);keys.Add("VEN_"+m.Groups[1].Value+"&DEV_"+m.Groups[2].Value);}
   else if((m=Regex.Match(id,@"^ACPI\\VEN_([A-Z0-9]{3,4})&DEV_([0-9A-F]{4})$")).Success){keys.Add("VEN_"+m.Groups[1].Value+"&DEV_"+m.Groups[2].Value);keys.Add(m.Groups[1].Value+m.Groups[2].Value);}
   else if((m=Regex.Match(id,@"^(?:SWC|SWD)\\(VEN_[0-9A-F]{4}&AID_[0-9A-F]{4})")).Success)keys.Add(m.Groups[1].Value);
   // Any other bus (UART, I2C, HID\VEN_…, vendor buses): an INF that fits names one of the device's own hardware IDs in full.
   else if(hardware.Contains(id)&&id.IndexOf('\\')>0&&id.Length>=8&&!id.StartsWith("*"))keys.Add(id);
  }
  return keys.ToList();
 }
 /// <summary>Text of an INF (UTF-16 with or without BOM, UTF-8, or single-byte), upper case; null when unreadable or too large.</summary>
 public static string InfText(string path){
  try{
   var info=new FileInfo(path);if(info.Length>MaxInf)return null;byte[] b=File.ReadAllBytes(path);string s;
   if(b.Length>=2&&b[0]==0xFF&&b[1]==0xFE)s=Encoding.Unicode.GetString(b,2,b.Length-2);
   else if(b.Length>=2&&b[0]==0xFE&&b[1]==0xFF)s=Encoding.BigEndianUnicode.GetString(b,2,b.Length-2);
   else if(b.Length>=3&&b[0]==0xEF&&b[1]==0xBB&&b[2]==0xBF)s=Encoding.UTF8.GetString(b,3,b.Length-3);
   else if(b.Length>=4&&b[1]==0&&b[3]==0)s=Encoding.Unicode.GetString(b);
   else s=Encoding.GetEncoding(28591).GetString(b);
   return s.ToUpperInvariant();
  }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
 }
 /// <summary>For each device: the folders (from <paramref name="dirs"/>) whose INFs name one of the device's model IDs.</summary>
 public static Dictionary<string,List<string>> Candidates(IEnumerable<string> dirs,IEnumerable<Device> devices,CancellationToken token,Action<string> log){
  var wanted=devices.Select(d=>new KeyValuePair<Device,List<string>>(d,Keys(d))).Where(x=>x.Value.Count>0).ToList();
  var result=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);foreach(var w in wanted)result[w.Key.Id]=new List<string>();
  if(wanted.Count==0)return result;
  int read=0;
  foreach(string dir in dirs){
   token.ThrowIfCancellationRequested();string[] infs;try{infs=DriverCatalog.FilesOf(dir,".inf",SearchOption.TopDirectoryOnly);}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
   var hit=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string inf in infs){token.ThrowIfCancellationRequested();string text=InfText(inf);read++;if(text==null)continue;
    foreach(var w in wanted)if(!hit.Contains(w.Key.Id)&&w.Value.Any(k=>text.IndexOf(k,StringComparison.Ordinal)>=0))hit.Add(w.Key.Id);}
   foreach(string id in hit)result[id].Add(dir);
  }
  if(log!=null)log("드라이버 폴더 미리 확인: INF "+read+"개 · 장치 "+wanted.Count+"개");
  return result;
 }
 public static void SelfTest(){
  var lan=new Device{Id="1",HardwareIds=new[]{"PCI\\VEN_10EC&DEV_8125&SUBSYS_012310EC&REV_05"},CompatibleIds=new[]{"PCI\\VEN_10EC&DEV_8125&REV_05","PCI\\VEN_10EC&DEV_8125","PCI\\CC_020000"}};
  var acpi=new Device{Id="2",HardwareIds=new[]{"ACPI\\AMDI0100","*AMDI0100"},CompatibleIds=new string[0]};
  var audio=new Device{Id="3",HardwareIds=new[]{"HDAUDIO\\FUNC_01&VEN_10EC&DEV_0269&SUBSYS_1F660103&REV_1002"},CompatibleIds=new[]{"HDAUDIO\\FUNC_01&VEN_10EC&DEV_0269"}};
  var bt=new Device{Id="4",HardwareIds=new[]{"USB\\VID_0E8D&PID_0616&REV_0100&MI_00"},CompatibleIds=new[]{"USB\\Class_E0&SubClass_01&Prot_01"}};
  Func<string,Device> one=id=>new Device{Id="x",HardwareIds=new[]{id},CompatibleIds=new string[0]};
  if(!Keys(one("SD\\VID_024C&PID_B723")).SequenceEqual(new[]{"VID_024C&PID_B723"})||!Keys(one("INTELAUDIO\\FUNC_01&VEN_10EC&DEV_0298&SUBSYS_10EC129E")).SequenceEqual(new[]{"VEN_10EC&DEV_0298"})
   ||!Keys(one("ACPI\\80860F14")).Contains("80860F14")||!Keys(one("ACPI\\VEN_8086&DEV_0F14")).Contains("80860F14")||!Keys(one("ACPI\\10EC5682")).Contains("10EC5682")
   ||!Keys(one("UART\\VEN_BCM&DEV_2E7E")).SequenceEqual(new[]{"UART\\VEN_BCM&DEV_2E7E"})||Keys(new Device{Id="y",HardwareIds=new string[0],CompatibleIds=new[]{"USB\\Class_FF"}}).Count!=0)throw new Exception("LocalIndex keys for other buses");
  if(!Keys(lan).SequenceEqual(new[]{"VEN_10EC&DEV_8125"})||!Keys(acpi).Contains("AMDI0100")||!Keys(acpi).Contains("VEN_AMDI&DEV_0100")||!Keys(audio).SequenceEqual(new[]{"VEN_10EC&DEV_0269"})||!Keys(bt).SequenceEqual(new[]{"VID_0E8D&PID_0616"}))throw new Exception("LocalIndex keys");
  string root=Path.Combine(Path.GetTempPath(),"sp-index-"+Guid.NewGuid().ToString("N"));
  try{
   string a=Path.Combine(root,"a"),b=Path.Combine(root,"b"),c=Path.Combine(root,"c");Directory.CreateDirectory(a);Directory.CreateDirectory(b);Directory.CreateDirectory(c);
   File.WriteAllBytes(Path.Combine(a,"lan.inf"),new byte[]{0xFF,0xFE}.Concat(Encoding.Unicode.GetBytes("[Models]\r\n%d%=x,pci\\ven_10ec&dev_8125\r\n")).ToArray());
   File.WriteAllText(Path.Combine(b,"gpio.inf"),"[Models]\r\n%d%=x,ACPI\\AMDI0100\r\n",Encoding.ASCII);
   File.WriteAllText(Path.Combine(c,"display.inf"),"[Models]\r\n%d%=x,PCI\\CC_0300\r\n",Encoding.ASCII);
   var map=Candidates(new[]{a,b,c},new[]{lan,acpi,audio},CancellationToken.None,null);
   if(!map["1"].SequenceEqual(new[]{a})||!map["2"].SequenceEqual(new[]{b})||map["3"].Count!=0)throw new Exception("LocalIndex candidates");
  }finally{try{Directory.Delete(root,true);}catch{}}
  Console.WriteLine("PASS local driver folder pre-filter: model ID keys (PCI/HD Audio/USB/ACPI), UTF-16/ASCII INF text, class-code-only folders skipped");
 }
}
}
