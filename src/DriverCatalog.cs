using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SellingPoint {
[DataContract] public class DriverRecord {
 [DataMember] public string Inf, Hash, Provider, DriverVersion, DriverDate, Class;
 [DataMember] public List<ModelRecord> Models=new List<ModelRecord>();
}
[DataContract] public class ModelRecord {
 [DataMember] public string Name, Decoration;
 /// <summary>Ids[0] = the entry's hardware ID, Ids[1..] = its compatible IDs, in INF order (most specific first).</summary>
 [DataMember] public string[] Ids;
 /// <summary>INF FeatureScore of the entry's DDInstall section (0x00 best .. 0xFF). Absent in older DB records → Windows default 0xFF.</summary>
 [DataMember(EmitDefaultValue=false)] public int? FeatureScore;
 /// <summary>Other x64 TargetOSVersion decorations listed on the same [Manufacturer] line. Windows reads only the single most specific applicable one,
 /// so an entry from a less specific section does not count when a better section applies (absent in older DB records → no check).</summary>
 [DataMember(EmitDefaultValue=false)] public string[] Alternatives;
}
[DataContract] public class DriverCatalog {
 [DataMember] public int Schema=1;
 [DataMember] public string Root, CreatedUtc;
 [DataMember] public List<DriverRecord> Drivers=new List<DriverRecord>();
 public static string Fingerprint(string file){using(var s=File.OpenRead(file))using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
 public static string Normalize(string id){return (id??"").Trim().ToUpperInvariant();}
 /// <summary>
 /// Comma-separated INF fields; quoted text keeps commas and "" is a literal quote (Microsoft "General Syntax Rules for INF Files").
 /// A quote that is never closed does not discard the line (or the whole INF): that one quote character is dropped and the line is read again,
 /// so the remaining IDs still split at commas. Installing still goes through Windows' own INF parser and compatibility check.
 /// </summary>
 public static string[] Fields(string s){
  var result=new List<string>();var b=new StringBuilder();bool quoted=false;int open=-1;
  for(int i=0;i<s.Length;i++){
   char c=s[i];if(c=='"'){if(quoted&&i+1<s.Length&&s[i+1]=='"'){b.Append('"');i++;}else{quoted=!quoted;if(quoted)open=i;}}
   else if(c==','&&!quoted){result.Add(b.ToString().Trim());b.Clear();}else b.Append(c);
  }
  if(quoted)return Fields(s.Remove(open,1));
  result.Add(b.ToString().Trim());return result.ToArray();
 }
 /// <summary>Position of the '=' between key and value, skipping '=' inside quotes ("Wi-Fi = 6E"=Install,ID). Falls back to the first '=' on unbalanced quotes.</summary>
 static int KeyEnd(string line){bool q=false;for(int i=0;i<line.Length;i++){if(line[i]=='"')q=!q;else if(line[i]=='='&&!q)return i;}return line.IndexOf('=');}
 /// <summary>DriverVer version with fewer than four parts ("1.2.3") read as Windows stores it (missing parts are 0 → "1.2.3.0"); anything else unchanged.</summary>
 public static string FullVersion(string v){
  v=(v??"").Trim();if(!Regex.IsMatch(v,@"^\d{1,5}(\.\d{1,5}){0,2}$"))return v;
  var parts=v.Split('.').ToList();while(parts.Count<4)parts.Add("0");return String.Join(".",parts);
 }
 /// <summary>Drops a ';' comment outside quotes. If a quote is never closed, that quote is ignored (as in <see cref="Fields"/>) so a comment after it is still removed.</summary>
 static string StripComment(string line){bool q=false;int open=-1;for(int i=0;i<line.Length;i++){if(line[i]=='"'){q=!q;if(q)open=i;}if(line[i]==';'&&!q)return line.Substring(0,i);}return q?StripComment(line.Remove(open,1)):line;}
 static string Resolve(string text,Dictionary<string,string> strings){
  string value=text.Trim().Trim('"');
  for(int n=0;n<8;n++){string old=value;value=Regex.Replace(value,@"%([^%]+)%",m=>strings.ContainsKey(m.Groups[1].Value)?strings[m.Groups[1].Value]:m.Value);if(value==old)break;}
  return value;
 }
 public static DriverRecord Parse(string text,string relativePath,string hash){
  var sections=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);string section="",pending="";
  var logical=new List<string>();
  foreach(string raw in text.Replace("\r","").Split('\n')){
   string line=StripComment(raw).Trim();if(line.Length==0)continue;
   line=pending+line;pending="";if(line.EndsWith("\\",StringComparison.Ordinal)){pending=line.Substring(0,line.Length-1);continue;}
   logical.Add(line);
  }
  if(pending.Trim().Length>0)logical.Add(pending.Trim()); // a continuation on the last line has nothing to join: keep what is there
  foreach(string line in logical){
   if(line.StartsWith("[")&&line.EndsWith("]")){section=line.Substring(1,line.Length-2).Trim();if(!sections.ContainsKey(section))sections[section]=new List<string>();continue;}
   if(sections.ContainsKey(section))sections[section].Add(line);
  }
  var strings=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  foreach(var sec in sections.Where(s=>s.Key.Equals("Strings",StringComparison.OrdinalIgnoreCase)||s.Key.StartsWith("Strings.",StringComparison.OrdinalIgnoreCase)).OrderBy(s=>s.Key.Equals("Strings",StringComparison.OrdinalIgnoreCase)?0:1))
   foreach(var line in sec.Value){int eq=line.IndexOf('=');if(eq>0){string key=line.Substring(0,eq).Trim();if(!strings.ContainsKey(key))strings[key]=line.Substring(eq+1).Trim().Trim('"');}}
  var record=new DriverRecord{Inf=relativePath,Hash=hash,Provider="",DriverVersion="",DriverDate="",Class=""};
  // DriverVer=mm/dd/yyyy[,w.x.y.z]: the version is optional.
  if(sections.ContainsKey("Version"))foreach(string line in sections["Version"]){int eq=line.IndexOf('=');if(eq<0)continue;string key=line.Substring(0,eq).Trim(),value=Resolve(line.Substring(eq+1),strings);if(key.Equals("Provider",StringComparison.OrdinalIgnoreCase))record.Provider=value;if(key.Equals("Class",StringComparison.OrdinalIgnoreCase))record.Class=value;if(key.Equals("DriverVer",StringComparison.OrdinalIgnoreCase)){var fields=Fields(value);if(fields.Length>=1&&fields[0].Length>0){record.DriverDate=fields[0];record.DriverVersion=fields.Length>1?FullVersion(fields[1]):"";}}}
  if(!sections.ContainsKey("Manufacturer"))return record;
  foreach(string line in sections["Manufacturer"]){
   int eq=KeyEnd(line);var fields=Fields(eq<0?line:line.Substring(eq+1));if(fields.Length==0)continue;
   string baseName=Resolve(fields[0],strings);
   var decorations=fields.Length>1?fields.Skip(1).Select(x=>Resolve(x,strings)).ToArray():new[]{""};
   var x64=decorations.Where(x=>x.StartsWith("NTamd64",StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
   foreach(string decoration in decorations){
    string models=baseName+(decoration.Length>0?"."+decoration:"");
    string[] others=x64.Where(x=>!x.Equals(decoration,StringComparison.OrdinalIgnoreCase)).ToArray();
    if(!sections.ContainsKey(models))continue;
    foreach(string modelLine in sections[models]){
     int modelEq=KeyEnd(modelLine);if(modelEq<0)continue;
     var f=Fields(modelLine.Substring(modelEq+1));if(f.Length<2)continue;
     var ids=f.Skip(1).Select(id=>Normalize(Resolve(id,strings))).Where(id=>id.Length>0&&!id.Contains("%")).Distinct().ToArray();
     if(ids.Length>0){int? feature=FeatureScoreOf(sections,Resolve(f[0],strings));record.Models.Add(new ModelRecord{Name=Resolve(modelLine.Substring(0,modelEq),strings),Decoration=decoration,Ids=ids,FeatureScore=feature,Alternatives=others.Length>0&&decoration.StartsWith("NTamd64",StringComparison.OrdinalIgnoreCase)?others:null});}
    }
   }
  }
  return record;
 }
 /// <summary>FeatureScore directive of a DDInstall section, most specific platform extension first (.NTamd64, .NT, undecorated). Accepts 0xFD, xFD or FD.</summary>
 static int? FeatureScoreOf(Dictionary<string,List<string>> sections,string install){
  foreach(string name in new[]{install+".NTamd64",install+".NT",install}){
   List<string> lines;if(!sections.TryGetValue(name,out lines))continue;
   foreach(string line in lines){int eq=line.IndexOf('=');if(eq<0||!line.Substring(0,eq).Trim().Equals("FeatureScore",StringComparison.OrdinalIgnoreCase))continue;
    string v=line.Substring(eq+1).Trim();if(v.StartsWith("0x",StringComparison.OrdinalIgnoreCase))v=v.Substring(2);else if(v.StartsWith("x",StringComparison.OrdinalIgnoreCase))v=v.Substring(1);
    int value;if(Int32.TryParse(v,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out value)&&value>=0&&value<=0xFF)return value;}
   return null; // the section exists: Windows uses its directive or the default
  }
  return null;
 }
 /// <summary>
 /// DriverVer date: month/day/four-digit year. Vendor INFs also write 1-2-2024 or 1.2.2024, so any single separator is accepted;
 /// ISO yyyy-mm-dd (catalog pages) too. Missing or invalid dates rank as 00/00/0000, like Windows.
 /// </summary>
 public static DateTime ParseDate(string value){
  string v=(value??"").Trim();DateTime d;
  if(DateTime.TryParseExact(v,new[]{"yyyy-MM-dd","yyyy-M-d"},System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out d))return d;
  var m=Regex.Match(v,@"^(\d{1,2})[/.\-](\d{1,2})[/.\-](\d{4})$");if(!m.Success)return DateTime.MinValue;
  int month=Int32.Parse(m.Groups[1].Value),day=Int32.Parse(m.Groups[2].Value),year=Int32.Parse(m.Groups[3].Value);
  return year>=1&&month>=1&&month<=12&&day>=1&&day<=DateTime.DaysInMonth(year,month)?new DateTime(year,month,day):DateTime.MinValue;
 }
 /// <summary>Identifier part (0xTHHH) of a rank; types 0x2000+ mean the device matched through one of its compatible IDs.</summary>
 public static int IdentifierScore(int rank){return rank&0xFFFF;}
 public static bool HardwareIdMatch(int rank){return rank!=Int32.MaxValue&&(rank&0xF000)<0x2000;}
 /// <summary>The device ID a rank points at: hardware ID i (types 1/2) or compatible ID j (types 3/4, j in the low byte for type 4).</summary>
 public static string MatchedId(int rank,string[] hardware,string[] compatible){
  if(rank==Int32.MaxValue||rank<0)return null;int id=rank&0xFFFF,type=id&0xF000;
  if(type<0x2000){int i=id&0x0FFF;return hardware!=null&&i<hardware.Length?hardware[i]:null;}
  int j=type==0x2000?(id&0x0FFF):(id&0xFF);return compatible!=null&&j<compatible.Length?compatible[j]:null;
 }
 /// <summary>
 /// Does the ID name a specific device model (vendor + device), not just a device class? PCI/USB/HID/HD-Audio IDs with DEV_/PID_ do;
 /// vendor-specific ACPI IDs (ACPI\AMDI0010, ACPI\VEN_AMDI&amp;DEV_0100) do; class codes (CC_, Class_), bare vendors and PNP0xxx do not.
 /// For PCI devices "PCI\VEN_x&amp;DEV_y" is a compatible ID, and most vendor INFs match through it, so this — not "hardware ID only" — is the auto-install bar.
 /// </summary>
 public static bool SpecificId(string id){
  id=Normalize(id);if(id.Length==0)return false;
  if(Regex.IsMatch(id,@"(\\|&)(VEN|VID)_[0-9A-Z]{4}&(DEV|PID)_[0-9A-Z]{4}"))return true;
  if(Regex.IsMatch(id,@"^ACPI\\VEN_[A-Z0-9]+&DEV_[A-Z0-9]+$"))return !id.StartsWith("ACPI\\VEN_PNP");
  if(Regex.IsMatch(id,@"^(ACPI\\|\*)[A-Z][A-Z0-9]{2,3}[0-9A-F]{4}$"))return !Regex.IsMatch(id,@"^(ACPI\\|\*)PNP");
  return false;
 }
 /// <summary>Hardware-ID match, or a compatible-ID match through an ID that still names the device model.</summary>
 public static bool SpecificMatch(int rank,string[] hardware,string[] compatible){return HardwareIdMatch(rank)||SpecificId(MatchedId(rank,hardware,compatible));}
 public static bool SupportsX64(string decoration,Version os){long key;return Target(decoration,os,out key);}
 /// <summary>
 /// TargetOSVersion rule (Microsoft "INF Manufacturer Section"): NTamd64[.Major[.Minor[.ProductType[.SuiteMask[.BuildNumber]]]]].
 /// Applies when the version (and, on the same version, the build) is not newer than this Windows. <paramref name="specificity"/> orders
 /// applicable decorations: the highest version/build wins, and a product-type-specific section beats a generic one of the same version.
 /// </summary>
 public static bool Target(string decoration,Version os,out long specificity){
  specificity=-1;string[] fields=(decoration??"").Split('.');if(!fields[0].Equals("NTamd64",StringComparison.OrdinalIgnoreCase)||fields.Length>6)return false;
  int[] parts=new int[5];for(int i=1;i<fields.Length;i++)if(fields[i].Length>0){
   string f=fields[i];if(f.StartsWith("0x",StringComparison.OrdinalIgnoreCase)){if(!Int32.TryParse(f.Substring(2),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out parts[i-1]))return false;}
   else if(!Int32.TryParse(f,out parts[i-1])||parts[i-1]<0)return false;
  }
  if(parts[2]!=0&&parts[2]!=1)return false; // Workstation-only helper
  if(parts[3]!=0)return false; // Suite-dependent INF needs native fallback, do not guess
  if(fields.Length>1&&fields[1].Length>0){var min=new Version(parts[0],parts[1]);var current=new Version(os.Major,os.Minor);if(current<min)return false;if(current==min&&parts[4]>os.Build)return false;}
  specificity=(long)Math.Min(parts[0],0xFFFF)*(1L<<40)+(long)Math.Min(parts[1],0xFF)*(1L<<32)+(long)Math.Min(parts[4],0xFFFFFF)*256L+(parts[2]==1?1L:0L);
  return true;
 }
 /// <summary>False when another applicable decoration of the same [Manufacturer] line is more specific: Windows then ignores this section.</summary>
 public static bool SelectedSection(ModelRecord m,Version os){
  long mine;if(!Target(m.Decoration,os,out mine))return false;
  foreach(string other in m.Alternatives??new string[0]){long key;if(Target(other,os,out key)&&key>mine)return false;}
  return true;
 }
 /// <summary>
 /// Windows driver rank 0xSSGGTHHH without the signature byte (every package in the DB is catalog-signed, so SS is equal for all of them).
 /// GG = INF FeatureScore (default 0xFF). THHH = identifier score as documented by Microsoft:
 ///   device hardware ID → INF hardware ID     0x0000 + device list position
 ///   device hardware ID → INF compatible ID   0x1000 + device list position
 ///   device compatible ID → INF hardware ID   0x2000 + device list position
 ///   device compatible ID → INF compatible ID 0x3000 + j + 0x100 × k  (j = device compatible-ID position,
 ///                                            k = position in the INF entry: its hardware ID is 0, its first compatible ID is 1)
 /// Lower is better. Int32.MaxValue = no match / not for this Windows.
 /// </summary>
 public static int Score(ModelRecord m,string[] hardware,string[] compatible,Version os){
  if(!SelectedSection(m,os))return Int32.MaxValue;
  var ids=(m.Ids??new string[0]).Select(Normalize).ToArray();if(ids.Length==0)return Int32.MaxValue;
  hardware=hardware??new string[0];compatible=compatible??new string[0];int best=Int32.MaxValue;
  for(int i=0;i<hardware.Length&&i<0x1000;i++){string h=Normalize(hardware[i]);if(h==ids[0]){best=Math.Min(best,i);break;}for(int k=1;k<ids.Length;k++)if(h==ids[k]){best=Math.Min(best,0x1000+i);break;}}
  if(best==Int32.MaxValue)for(int j=0;j<compatible.Length&&j<0x100;j++){string c=Normalize(compatible[j]);if(c==ids[0]){best=Math.Min(best,0x2000+j);break;}for(int k=1;k<ids.Length&&k<=0xF;k++)if(c==ids[k]){best=Math.Min(best,0x3000+j+k*0x100);break;}}
  if(best==Int32.MaxValue)return best;
  return ((m.FeatureScore??0xFF)<<16)|best;
 }
 public IEnumerable<DriverRecord> Candidates(string[] hw,string[] compatible,Version os){return Drivers.Select(d=>new{Record=d,Rank=d.Models.Select(m=>Score(m,hw,compatible,os)).DefaultIfEmpty(Int32.MaxValue).Min()}).Where(x=>x.Rank!=Int32.MaxValue).OrderBy(x=>x.Rank).Select(x=>x.Record);}
 /// <summary>Files in <paramref name="dir"/> with the extension <paramref name="ext"/> (".inf", ".cat"), matched case-insensitively on every file system
 /// (packages contain names such as "netaapl64.Inf" and "HDXRT.CAT") and without Windows' rule that "*.inf" also matches "*.info".</summary>
 public static string[] FilesOf(string dir,string ext,SearchOption option){return Directory.GetFiles(dir,"*",option).Where(f=>f.EndsWith(ext,StringComparison.OrdinalIgnoreCase)).ToArray();}
 public static bool HasFile(string dir,string ext){return Directory.EnumerateFiles(dir).Any(f=>f.EndsWith(ext,StringComparison.OrdinalIgnoreCase));}
 public static IEnumerable<string> InfFiles(string root,CancellationToken token,Action<string> log){
  var todo=new Stack<string>();todo.Push(root);
  while(todo.Count>0){token.ThrowIfCancellationRequested();string dir=todo.Pop();string[] files,sub;
   try{files=Directory.GetFiles(dir).Where(f=>f.EndsWith(".inf",StringComparison.OrdinalIgnoreCase)).ToArray();sub=Directory.GetDirectories(dir);}catch(IOException e){log(e.Message);continue;}catch(UnauthorizedAccessException e){log(e.Message);continue;}
   foreach(string f in files)yield return f;
   foreach(string d in sub)if((File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)todo.Push(d);
  }
 }
 public static DriverCatalog Build(string root,CancellationToken token,Action<string> log){
  var c=new DriverCatalog{Root=Path.GetFullPath(root),CreatedUtc=DateTime.UtcNow.ToString("o")};
  foreach(string f in InfFiles(c.Root,token,log)){
   token.ThrowIfCancellationRequested();try{
    if(new FileInfo(f).Length>16*1024*1024){log("INF 크기 제한으로 제외: "+f);continue;}
    string text;using(var r=new StreamReader(f,Encoding.Default,true))text=r.ReadToEnd();
    var d=Parse(text,f.Substring(c.Root.TrimEnd(Path.DirectorySeparatorChar).Length+1),Fingerprint(f));if(d.Models.Count>0)c.Drivers.Add(d);
   }catch(Exception e){if(!(e is IOException||e is UnauthorizedAccessException||e is FormatException))throw;log("INF 제외: "+f+" / "+e.Message);}
  }
  return c;
 }
 public string PathFor(DriverRecord d){
  string prefix=Root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
  if(Path.IsPathRooted(d.Inf))throw new InvalidDataException("목록의 INF 경로가 잘못됐습니다.");
  string p=Path.GetFullPath(Path.Combine(prefix,d.Inf));if(!p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("INF 경로가 드라이버 폴더를 벗어납니다.");return p;
 }
 public void Save(string file){string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";try{using(var s=File.Create(temp))new DataContractJsonSerializer(typeof(DriverCatalog)).WriteObject(s,this);if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);}finally{if(File.Exists(temp))File.Delete(temp);}}
 public static DriverCatalog Load(string file){using(var s=File.OpenRead(file)){if(s.Length>64*1024*1024)throw new InvalidDataException("목록 크기 초과");var c=(DriverCatalog)new DataContractJsonSerializer(typeof(DriverCatalog)).ReadObject(s);if(c.Schema!=1||String.IsNullOrEmpty(c.Root)||c.Drivers==null)throw new InvalidDataException("지원하지 않는 목록");return c;}}
 public static void SelfTest(){
  string sample="[Version]\nProvider=%vendor%\nDriverVer=09/01/2026,1.2.3.4\nClass=Net\n[Manufacturer]\n%vendor%=Models,NTamd64.10.0...22000,NTarm64\n[Models.NTamd64.10.0...22000]\n%name%=Install,PCI\\VEN_1234&DEV_5678,\\\n PCI\\VEN_1234\n[Models.NTarm64]\nOther=Install,PCI\\ARM_ONLY\n[Strings]\nvendor=\"Example, Inc.\"\nname=\"Adapter; A\" ;comment\n[Unrelated]\nFake=Install,PCI\\FAKE\n";
  var r=Parse(sample,"test.inf","abc");
  if(r.Provider!="Example, Inc."||r.Models.Count!=2||r.Models[0].Name!="Adapter; A"||r.Models[0].Ids.Length!=2)throw new Exception("INF parser test failed");
  if(Score(r.Models[0],new[]{"pci\\ven_1234&dev_5678"},new string[0],new Version(10,0,22631))!=0xFF0000)throw new Exception("Exact ID match failed");
  if(Score(r.Models[0],new[]{"PCI\\VEN_1234&DEV_56780"},new string[0],new Version(10,0,22631))!=Int32.MaxValue)throw new Exception("Substring false positive");
  if(Score(r.Models[0],new string[0],new[]{"PCI\\VEN_1234"},new Version(10,0,22631))!=0xFF3100)throw new Exception("Compatible ID match failed");
  // Microsoft identifier-score table, FeatureScore and DriverVer date
  var m=new ModelRecord{Decoration="NTamd64",Ids=new[]{"PCI\\VEN_1&DEV_2&SUBSYS_3","PCI\\VEN_1&DEV_2&REV_01","PCI\\VEN_1&DEV_2"}};
  string[] hw={"PCI\\VEN_1&DEV_2&SUBSYS_3&REV_01","PCI\\VEN_1&DEV_2&SUBSYS_3"},cp={"PCI\\VEN_1&DEV_2&REV_01","PCI\\VEN_1&DEV_2"};var os=new Version(10,0,26100);
  if(Score(m,hw,cp,os)!=0xFF0001)throw new Exception("type 1: device hardware ID #1 = INF hardware ID");
  if(Score(m,new[]{"PCI\\VEN_1&DEV_2&REV_01"},new string[0],os)!=0xFF1000)throw new Exception("type 2: device hardware ID = INF compatible ID");
  if(Score(m,new string[0],new[]{"X","PCI\\VEN_1&DEV_2&SUBSYS_3"},os)!=0xFF2001)throw new Exception("type 3: device compatible ID = INF hardware ID");
  if(Score(m,new string[0],cp,os)!=0xFF3100||Score(m,new string[0],new[]{"PCI\\VEN_1&DEV_2"},os)!=0xFF3200||Score(m,new string[0],new[]{"X","PCI\\VEN_1&DEV_2"},os)!=0xFF3201)throw new Exception("type 4: j + 0x100*k (first INF compatible ID is k=1)");
  // Windows reads only the most specific applicable decorated Models section of a [Manufacturer] line
  var dec=Parse("[Version]\nDriverVer=10/01/2025,1.0.0.0\n[Manufacturer]\nM=Models,NTamd64,NTamd64.10.0...22000,NTx86\n[Models.NTamd64]\nOld=I,PCI\\VEN_1&DEV_9\nBoth=I,PCI\\VEN_1&DEV_8\n[Models.NTamd64.10.0...22000]\nBoth=I,PCI\\VEN_1&DEV_8\n[Models.NTx86]\nX=I,PCI\\VEN_1&DEV_9\n","d.inf","h");
  var oldOnly=dec.Models.First(x=>x.Name=="Old");var win10=new Version(10,0,19045);var win11=new Version(10,0,22631);
  if(oldOnly.Alternatives==null||oldOnly.Alternatives.Length!=1||dec.Models.Any(x=>x.Decoration=="NTx86"&&x.Alternatives!=null))throw new Exception("decoration alternatives recorded");
  if(Score(oldOnly,new[]{"PCI\\VEN_1&DEV_9"},new string[0],win10)!=0xFF0000||Score(oldOnly,new[]{"PCI\\VEN_1&DEV_9"},new string[0],win11)!=Int32.MaxValue)throw new Exception("generic section ignored when a Windows 11 section applies");
  var cat=new DriverCatalog{Root="x"};cat.Drivers.Add(dec);
  if(cat.Candidates(new[]{"PCI\\VEN_1&DEV_8"},new string[0],win11).Count()!=1||cat.Candidates(new[]{"PCI\\VEN_1&DEV_8"},new string[0],win10).Count()!=1)throw new Exception("device listed in the applicable section still matches");
  long a,b;if(!Target("NTamd64.10.0.1",win11,out a)||!Target("NTamd64.10.0",win11,out b)||a<=b||!Target("NTamd64.6.3",win11,out a)||a>=b)throw new Exception("decoration specificity order");
  var fs=Parse("[Version]\nDriverVer=10/01/2025,1.0.0.0\n[Manufacturer]\nM=Models,NTamd64\n[Models.NTamd64]\nA=Inst,PCI\\VEN_1&DEV_2\nB=Plain,PCI\\VEN_1&DEV_3\n[Inst.NTamd64]\nFeatureScore=0xFD\n[Plain]\nCopyFiles=x\n","f.inf","h");
  if(fs.Models[0].FeatureScore!=0xFD||fs.Models[1].FeatureScore!=null||Score(fs.Models[0],new[]{"PCI\\VEN_1&DEV_2"},new string[0],os)!=0xFD0000)throw new Exception("FeatureScore");
  string[] phw={"PCI\\VEN_10EC&DEV_8125&SUBSYS_012310EC&REV_05","PCI\\VEN_10EC&DEV_8125&SUBSYS_012310EC","PCI\\VEN_10EC&DEV_8125&CC_020000"},pcp={"PCI\\VEN_10EC&DEV_8125&REV_05","PCI\\VEN_10EC&DEV_8125","PCI\\VEN_10EC&CC_020000","PCI\\VEN_10EC","PCI\\CC_020000"};
  if(MatchedId(0xFF2001,phw,pcp)!="PCI\\VEN_10EC&DEV_8125"||MatchedId(0xFF3102,phw,pcp)!="PCI\\VEN_10EC&CC_020000"||MatchedId(0xFF0001,phw,pcp)!=phw[1])throw new Exception("matched ID from rank");
  if(!SpecificMatch(0xFF2001,phw,pcp)||SpecificMatch(0xFF2002,phw,pcp)||SpecificMatch(0xFF2003,phw,pcp)||SpecificMatch(0xFF2004,phw,pcp)||!SpecificMatch(0xFF0002,phw,pcp))throw new Exception("PCI VEN&DEV compatible match is device-specific; class/vendor-only are not");
  if(!SpecificId("ACPI\\AMDI0010")||!SpecificId("*AMDI0010")||!SpecificId("ACPI\\VEN_AMDI&DEV_0100")||SpecificId("ACPI\\PNP0C0A")||SpecificId("*PNP0C0A")||!SpecificId("HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257")||SpecificId("HDAUDIO\\FUNC_01&VEN_10EC")||!SpecificId("USB\\VID_0E8D&PID_0616&MI_00")||SpecificId("USB\\Class_E0&SubClass_01&Prot_01"))throw new Exception("specific ID forms");
  if(ParseDate("10/01/2025")!=new DateTime(2025,10,1)||ParseDate("bad")!=DateTime.MinValue||!HardwareIdMatch(0xFF1005)||HardwareIdMatch(0xFF2000))throw new Exception("date / match type helpers");
  if(SupportsX64("NTarm64",new Version(10,0,22631))||SupportsX64("NTamd64.10.0...22631",new Version(10,0,19045))||SupportsX64("NTamd64.10.0.3",new Version(10,0,22631)))throw new Exception("Platform filter failed");
  if(!SupportsX64("NTamd64",new Version(10,0,19045)))throw new Exception("Generic x64 failed");
  var c=new DriverCatalog{Root=Path.GetTempPath()};bool bad=false;try{c.PathFor(new DriverRecord{Inf="../escape.inf"});}catch(InvalidDataException){bad=true;}if(!bad)throw new Exception("Catalog path traversal");
  c.Drivers.Add(r);string file=Path.Combine(Path.GetTempPath(),"sp-catalog-"+Guid.NewGuid().ToString("N")+".json");try{c.Save(file);if(Load(file).Drivers[0].Models[0].Name!="Adapter; A")throw new Exception("Catalog serialization failed");c.Save(file);}finally{if(File.Exists(file))File.Delete(file);}
  // Untidy vendor INFs: one bad line must not hide every other device of the INF (SDIO's indexer keeps going too; Windows re-checks before install)
  const string head="[Version]\nClass=Net\nProvider=V\nDriverVer=01-02-2024,1.2.3\n[Manufacturer]\nV=M,NTamd64\n[M.NTamd64]\n";
  var quote=Parse(head+"\"A\"=I,PCI\\VEN_1&DEV_1\n\"B\"=I,\"PCI\\VEN_1&DEV_2, PCI\\VEN_1&DEV_3\n\"C = 6E\"=I,PCI\\VEN_1&DEV_4\n[Strings]\nX=\"never closed\n","q.inf","h");
  if(quote.Models.Count!=3||quote.Models[1].Ids.Length!=2||quote.Models[1].Ids[1]!="PCI\\VEN_1&DEV_3"||quote.Models[2].Name!="C = 6E"||quote.Models[2].Ids[0]!="PCI\\VEN_1&DEV_4")throw new Exception("unclosed quote / '=' inside a quoted name");
  if(quote.DriverVersion!="1.2.3.0"||ParseDate(quote.DriverDate)!=new DateTime(2024,1,2)||ParseDate("1.2.2024")!=new DateTime(2024,1,2)||ParseDate("2024-1-2")!=new DateTime(2024,1,2)||ParseDate("13/01/2024")!=DateTime.MinValue||ParseDate("01/02/24")!=DateTime.MinValue)throw new Exception("lenient DriverVer date/version");
  if(FullVersion("10.0.1.5")!="10.0.1.5"||FullVersion("7")!="7.0.0.0"||FullVersion("1.2.3.4.5")!="1.2.3.4.5"||FullVersion("v1.2")!="v1.2")throw new Exception("FullVersion");
  var note=Parse(head+"\"B\"=I,\"PCI\\VEN_1&DEV_2, PCI\\VEN_1&DEV_3 ; note\n","n.inf","h");
  if(note.Models.Count!=1||note.Models[0].Ids.Length!=2||note.Models[0].Ids[1]!="PCI\\VEN_1&DEV_3")throw new Exception("comment after an unclosed quote");
  var tail=Parse(head+"A=I,PCI\\VEN_1&DEV_1, \\\n","t.inf","h");
  if(tail.Models.Count!=1||tail.Models[0].Ids.Length!=1)throw new Exception("continuation on the last line");
  Console.WriteLine("PASS independent INF parser, exact/compatible ID, architecture/build, path and JSON tests");
 }
}
}
