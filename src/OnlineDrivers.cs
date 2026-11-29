using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace SellingPoint {
[DataContract] public sealed class OnlineDriver {
 [DataMember] public string Id, Title, Provider, HardwareId, Class, Date, DeviceNames, CurrentVersions, MatchKind, EulaText;
 [DataMember] public int Revision, Problem;
 [DataMember] public long Bytes;
 [DataMember] public bool Downloaded, EulaAccepted;
 public string Key {get{return Id+":"+Revision;}}
}
[DataContract] public sealed class OnlineSnapshot {
 [DataMember] public string CheckedUtc=DateTime.UtcNow.ToString("o"),Source="Windows Update Agent / configured update service";
 [DataMember] public List<OnlineDriver> Drivers;
}
public static class OnlineDrivers {
 internal static Func<string,object> Factory=name=>{Type type=Type.GetTypeFromProgID(name);if(type==null)throw new InvalidOperationException("Windows Update API를 사용할 수 없습니다.");return Activator.CreateInstance(type);};
 static dynamic Create(string name){return Factory(name);}
 static void Release(object value){if(value!=null&&Marshal.IsComObject(value))Marshal.FinalReleaseComObject(value);}
 static string Hex(int code){return "0x"+unchecked((uint)code).ToString("X8");}
 public static bool Firmware(string driverClass,string title){return String.Equals(driverClass,"Firmware",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(title??"",@"\b(firmware|bios|uefi)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);}
 public static List<Device> MatchDevices(string id,IEnumerable<Device> devices){string norm=DriverCatalog.Normalize(id);if(norm.Length==0)return new List<Device>();return devices.Where(d=>d.HardwareIds.Concat(d.CompatibleIds).Any(x=>DriverCatalog.Normalize(x)==norm)).ToList();}
 static OnlineDriver Read(dynamic u,IEnumerable<Device> devices){
  string hw=Convert.ToString(u.DriverHardwareID);var matching=MatchDevices(hw,devices);
  var item=new OnlineDriver {Id=Convert.ToString(u.Identity.UpdateID),Revision=Convert.ToInt32(u.Identity.RevisionNumber),Title=Convert.ToString(u.Title),Provider=Convert.ToString(u.DriverProvider),HardwareId=hw,Class=Convert.ToString(u.DriverClass),Date=Convert.ToDateTime(u.DriverVerDate).ToString("yyyy-MM-dd"),Problem=Convert.ToInt32(u.DeviceProblemNumber),Bytes=Convert.ToInt64(u.MaxDownloadSize),Downloaded=Convert.ToBoolean(u.IsDownloaded),EulaAccepted=Convert.ToBoolean(u.EulaAccepted),EulaText=Convert.ToString(u.EulaText)};
  item.DeviceNames=String.Join("; ",matching.Select(d=>d.Name));item.CurrentVersions=String.Join("; ",matching.Select(d=>d.Version).Distinct());
  item.MatchKind=matching.Any(d=>d.HardwareIds.Any(x=>DriverCatalog.Normalize(x)==DriverCatalog.Normalize(hw)))?"하드웨어 ID 일치":matching.Count>0?"호환 ID 일치":"Windows 적용 가능 판정";
  return item;
 }
 // WUA ServerSelection: 0 = default (managed server or Windows Update), 2 = Windows Update explicitly.
 // Search tries the default first and falls back to Windows Update when the default fails or offers no driver; Apply re-searches on the same server.
 static int selectedServer=0;
 public static string LastError;
 /// <summary>OperationResultCode 2 = succeeded, 3 = succeeded with errors (some categories unreachable, returned updates are valid).</summary>
 public static bool Usable(int code){return code==2||code==3;}
 public static List<OnlineDriver> Search(List<Device> devices,bool includeNormal,Action<string> log){return Search(devices,includeNormal,log,null);}
 /// <param name="wanted">When given, the Windows Update fallback also runs if the default server answered but offered nothing the caller needs.</param>
 public static List<OnlineDriver> Search(List<Device> devices,bool includeNormal,Action<string> log,Func<OnlineDriver,bool> wanted){
  LastError=null;Exception failure=null;List<OnlineDriver> empty=null;
  foreach(int server in new[]{0,2}){
   try{var rows=SearchOn(server,devices,includeNormal,log);selectedServer=server;if(rows.Any(wanted??(x=>true)))return rows;if(empty==null||rows.Count>empty.Count)empty=rows;if(server==0)log("기본 업데이트 경로에서 드라이버 후보 없음 · Windows Update 서버에 직접 다시 확인합니다.");}
   catch(Exception ex){if(failure==null)failure=ex;log("Windows Update 검색 실패 (서버 선택 "+server+"): "+ex.Message);}
  }
  if(empty!=null)return empty;
  LastError=failure==null?"알 수 없는 오류":failure.Message;throw failure??new Exception(LastError);
 }
 static List<OnlineDriver> SearchOn(int server,List<Device> devices,bool includeNormal,Action<string> log){
  dynamic session=null,searcher=null,result=null;
  try{
   session=Create("Microsoft.Update.Session");session.ClientApplicationID="SellingPoint Driver Helper";
   searcher=session.CreateUpdateSearcher();searcher.Online=true;searcher.ServerSelection=server;
   log(server==0?"Windows 공식 API로 드라이버 검색 중 (PC의 기본 업데이트 경로). 처음엔 몇 분 걸릴 수 있습니다.":"Windows Update 서버에서 드라이버 직접 검색 중");
   result=searcher.Search("IsInstalled=0 and IsHidden=0 and Type='Driver'");
   int code=Convert.ToInt32(result.ResultCode);if(!Usable(code))throw new Exception("온라인 검색이 성공하지 못했습니다. 결과 코드 "+code);if(code==3)log("일부 업데이트 범주를 확인하지 못했지만 받은 결과로 계속합니다 (결과 코드 3).");
   var found=new List<OnlineDriver>();int excluded=0;
   for(int i=0;i<Convert.ToInt32(result.Updates.Count);i++){
    dynamic u=result.Updates.Item(i);
    try{
     OnlineDriver item=Read(u,devices);
     if(Firmware(item.Class,item.Title)||Convert.ToBoolean(u.InstallationBehavior.CanRequestUserInput)){excluded++;continue;}
     var matching=MatchDevices(item.HardwareId,devices);
     if(!includeNormal&&item.Problem==0&&!matching.Any(d=>d.Problem!=0))continue;
     found.Add(item);
    }finally{Release((object)u);}
   }
   log("온라인 후보 "+found.Count+"개 / 펌웨어·대화형 설치 제외 "+excluded+"개 / 전체 드라이버 업데이트 "+Convert.ToInt32(result.Updates.Count)+"개");
   foreach(var f in found)log("  WU 후보: "+f.Title+" / "+f.HardwareId+" / "+f.MatchKind);
   return found.GroupBy(u=>u.Key).Select(g=>g.First()).ToList();
  }finally{Release((object)result);Release((object)searcher);Release((object)session);}
 }
 public static void Save(List<OnlineDriver> rows,string path){
  string tmp=path+".tmp";try{using(var s=File.Create(tmp))new DataContractJsonSerializer(typeof(OnlineSnapshot)).WriteObject(s,new OnlineSnapshot{Drivers=rows});if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 /// <summary>
 /// Download (and install) the selected Windows Update drivers. Without <paramref name="skip"/> any problem stops the whole batch (general tab).
 /// With it, each driver stands on its own: a stale, changed or failed item is reported through <paramref name="skip"/> and the others continue.
 /// </summary>
 public static void Apply(List<OnlineDriver> selected,bool install,Action<string> log,Action<string> progress=null,Action<OnlineDriver,string> skip=null){
  dynamic session=null,searcher=null,collection=null,downloader=null,downloadResult=null,installer=null,installResult=null;
  var held=new List<object>();
  try {
   session=Create("Microsoft.Update.Session");session.ClientApplicationID="SellingPoint Driver Helper 0.5";
   searcher=session.CreateUpdateSearcher();searcher.Online=true;searcher.ServerSelection=selectedServer;
   collection=Create("Microsoft.Update.UpdateColl");
   if(progress!=null)progress("2/4 · 설치 대상 다시 확인 중");
   var items=new List<OnlineDriver>(); // parallel to the collection
   foreach(var item in selected.GroupBy(x=>x.Key).Select(g=>g.First())){
    Guid guid;if(!Guid.TryParse(item.Id,out guid)||item.Revision<0)throw new InvalidDataException("잘못된 업데이트 ID");
    log("현재 적용 가능 여부 재확인: "+item.Title);
    dynamic result=searcher.Search("IsInstalled=0 and IsHidden=0 and Type='Driver' and UpdateID='"+guid.ToString()+"' and RevisionNumber="+item.Revision);
    try{
     try{
      if(!Usable(Convert.ToInt32(result.ResultCode))||Convert.ToInt32(result.Updates.Count)!=1)throw new Exception("후보가 변경됐거나 이미 설치됐습니다. 온라인 검색을 다시 하세요: "+item.Title);
      dynamic u=result.Updates.Item(0);held.Add((object)u);
      if(Convert.ToInt32(u.Type)!=2||Firmware(Convert.ToString(u.DriverClass),Convert.ToString(u.Title))||Convert.ToBoolean(u.InstallationBehavior.CanRequestUserInput))throw new Exception("지원 범위 밖의 업데이트입니다.");
      if(Convert.ToString(u.EulaText)!=(item.EulaText??""))throw new Exception("사용 조건이 변경됐습니다. 다시 검색 후 확인하세요.");
      if(!Convert.ToBoolean(u.EulaAccepted))u.AcceptEula(); // Explicit consent in the selection confirmation dialog.
      collection.Add(u);items.Add(item);
     }catch(Exception ex){if(skip==null||ex is InvalidDataException)throw;skip(item,ex.Message);}
    }finally{Release((object)result);}
   }
   if(Convert.ToInt32(collection.Count)==0){if(skip!=null)return;throw new Exception("선택된 드라이버가 없습니다.");}
   downloader=session.CreateUpdateDownloader();downloader.Updates=collection;downloader.IsForced=false;
   log("선택한 드라이버 다운로드 중. 저장과 서명 검증은 Windows Update가 처리합니다.");
   if(progress!=null)progress("3/4 · 드라이버 다운로드 중");
   downloadResult=downloader.Download();bool failed=false;var ready=new List<int>();
   for(int i=0;i<Convert.ToInt32(collection.Count);i++){
    dynamic r=downloadResult.GetUpdateResult(i);dynamic u=collection.Item(i);
    try{int code=Convert.ToInt32(r.ResultCode);log("다운로드: "+u.Title+" / 결과 "+code+" / "+Hex(Convert.ToInt32(r.HResult)));if(code!=2||!Convert.ToBoolean(u.IsDownloaded)){failed=true;if(skip!=null)skip(items[i],"다운로드 실패 (결과 "+code+")");}else ready.Add(i);}finally{Release((object)r);/* collection owns u; do not release shared RCW */}
   }
   if(skip==null&&(failed||Convert.ToInt32(downloadResult.ResultCode)!=2))throw new Exception("일부 드라이버 다운로드가 실패했습니다. 설치는 시작하지 않았습니다.");
   if(skip!=null&&ready.Count<Convert.ToInt32(collection.Count)){
    // install only what downloaded completely
    if(ready.Count==0)return;
    dynamic kept=Create("Microsoft.Update.UpdateColl");var keptItems=new List<OnlineDriver>();foreach(int i in ready){kept.Add(collection.Item(i));keptItems.Add(items[i]);}
    Release((object)collection);collection=kept;items=keptItems;
   }
   if(!install){log("다운로드 완료. 이 PC의 Windows 업데이트 캐시에 저장했으며 설치하지 않았습니다.");return;}
   installer=session.CreateUpdateInstaller();installer.Updates=collection;installer.IsForced=false;installer.AllowSourcePrompts=false;
   if(Convert.ToBoolean(installer.IsBusy)||Convert.ToBoolean(installer.RebootRequiredBeforeInstallation))throw new Exception("다른 설치가 진행 중이거나 먼저 재부팅해야 합니다.");
   log("선택한 드라이버 설치 중");if(progress!=null)progress("4/4 · 드라이버 설치 중");installResult=installer.Install();failed=false;
   for(int i=0;i<Convert.ToInt32(collection.Count);i++){
    dynamic r=installResult.GetUpdateResult(i);dynamic u=collection.Item(i);
    try{int code=Convert.ToInt32(r.ResultCode);log("설치: "+u.Title+" / 결과 "+code+" / "+Hex(Convert.ToInt32(r.HResult))+" / 재부팅 필요 "+r.RebootRequired);if(code!=2){failed=true;if(skip!=null)skip(items[i],"설치 실패 (결과 "+code+" / "+Hex(Convert.ToInt32(r.HResult))+")");}}finally{Release((object)r);}
   }
   if(Convert.ToBoolean(installResult.RebootRequired))log("재부팅이 필요합니다. 작업을 저장한 뒤 직접 재부팅하세요.");
   if(skip==null&&(failed||Convert.ToInt32(installResult.ResultCode)!=2))throw new Exception("일부 드라이버 설치가 실패했습니다. 이미 설치된 항목은 자동 롤백되지 않습니다. 로그와 장치 상태를 확인하세요.");
   log("선택 드라이버 설치 요청 성공. 장치를 다시 스캔합니다.");
  }finally{
   Release((object)installResult);Release((object)installer);Release((object)downloadResult);Release((object)downloader);Release((object)collection);
   foreach(var u in held)Release(u);Release((object)searcher);Release((object)session);
  }
 }
 public static void SelfTest(){
  var d=new Device {HardwareIds=new[]{"PCI\\VEN_1234&DEV_5678"},CompatibleIds=new[]{"PCI\\VEN_1234"}};
  if(MatchDevices("pci\\ven_1234&dev_5678",new[]{d}).Count!=1||MatchDevices("PCI\\VEN_1234&DEV_567",new[]{d}).Count!=0)throw new Exception("Online exact ID match test failed");
  if(!Firmware("Firmware","Example")||!Firmware("System","Vendor BIOS update")||Firmware("Net","Ethernet driver"))throw new Exception("Firmware filter test failed");
  Console.WriteLine("PASS online candidate ID matching and firmware exclusion tests");
 }
}
}
