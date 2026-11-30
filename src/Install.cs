// Install engine (UI-free): the install run, item by item.
//  1. prepare everything while the run can still be cancelled: DB packages (offline pack/cache/Microsoft, SHA-256 + signatures), Windows'
//     compatibility check per device, catalog packages (download, hash, signatures, Windows ranks the INFs; the next option is tried when one
//     does not fit), USB folders copied to this PC (a USB controller driver installed in the same run can reset the USB bus), restore point,
//     backup of the installed drivers;
//  2. install: chipset first, then storage, network, graphics, audio, Bluetooth; a device that changed in the meantime (Windows Update may
//     have installed an equal or better driver) is skipped; one device's problem never stops the others;
//  3. look at every device again and record what actually happened (PackageOutcome).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace SellingPoint {
public sealed class InstallOptions {
 public bool Unattended,RestorePoint=true,Offline;
 /// <summary>The person accepted the licence terms shown for the selected Windows Update items (button run). Unattended runs without it skip such items.</summary>
 public bool EulaConsent;
 /// <summary>Folder for a backup of the installed third-party drivers before installing; null = none this run.</summary>
 public string BackupDir;
 public string Cache,LogDir;
 /// <summary>Question for the person (restore point failed, program runs from USB while a USB controller driver is selected …); null or unattended = go on.</summary>
 public Func<string,bool> Confirm;
 /// <summary>Called once when installing starts (from here on the run cannot be cancelled); runs on the engine's thread.</summary>
 public Action Installing;
}
public sealed class InstallReport {
 /// <summary>Result per device (key = device ID, or "wu:"+update for Windows Update) → (name · source, result text).</summary>
 public Dictionary<string,KeyValuePair<string,string>> Outcomes=new Dictionary<string,KeyValuePair<string,string>>(StringComparer.OrdinalIgnoreCase);
 public HashSet<string> Touched=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 public bool Reboot,Scanned,Started,NetworkInstalled;public string Error;public List<Device> After=new List<Device>();
 public int Applied{get{return Outcomes.Values.Count(x=>AutoOptions.Applied(x.Value));}}
 public int NotApplied{get{return Outcomes.Count-Applied;}}
}
public static class InstallEngine {
 /// <summary>Set once the person chose to go on without a restore point; later installs of the same run do not ask again (on a PC with System
 /// Protection off it fails the same way every time).</summary>
 public static bool RestoreFailureAccepted;
 /// <summary>Warning about where the program runs (USB controller driver while running from USB …); null = fine. Set by the program.</summary>
 public static Func<List<PlanItem>,string> LocationWarning=items=>null;
 public static Func<string> SetupApiLog=()=>InstallSafety.SetupApiLog;
 /// <summary>Re-hash of an unpacked DB package right before installing from it.</summary>
 public static Action<DriverPackage,string> VerifyTree=PackageTransfer.VerifyTree;

 static string Label(PlanItem i){switch(i.Source){case PlanSource.Package:return "DB";case PlanSource.Catalog:return "카탈로그";case PlanSource.Local:return i.Origin=="이전 Windows"?"이전 Windows":"USB";case PlanSource.WindowsUpdate:return "Windows Update";default:return "";}}
 /// <summary>Null when the candidate is still an improvement for the device as it is now; otherwise why it is skipped.</summary>
 public static string StillWanted(List<Device> now,Candidate c){
  if(now==null)return null;var d=now.FirstOrDefault(x=>String.Equals(x.Id,c.Device.Id,StringComparison.OrdinalIgnoreCase));if(d==null)return "장치가 분리되었습니다";
  if(TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d)||TierSearch.Reinstallable(d))return null;
  DateTime date;if(!DateTime.TryParseExact(c.Date??"","yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out date))date=DateTime.MinValue;
  var m=DriverStatus.Match(d,c.Rank);var a=DriverStatus.Age(d,date,c.Version);
  return m==MatchKind.Better||(m==MatchKind.Same&&a==AgeKind.Newer)?null:"이미 같거나 더 잘 맞는 드라이버가 설치됨";
 }
 public static InstallReport Run(List<PlanItem> items,List<Device> inventory,InstallOptions o,CancellationToken token,Action<string> log,Action<string> phase,Action<PlanItem,string> state){
  var report=new InstallReport();phase=phase??(s=>{});state=state??((i,s)=>{});var baseLog=log??(s=>{});
  log=s=>{if(s!=null&&s.Contains("재부팅이 필요합니다"))report.Reboot=true;baseLog(s);};
  var selected=items.Where(i=>i.Selected&&i.Source!=PlanSource.None).ToList();
  var packages=selected.Where(i=>i.Source==PlanSource.Package).ToList();
  var catalogs=selected.Where(i=>i.Source==PlanSource.Catalog).ToList();
  var locals=selected.Where(i=>i.Source==PlanSource.Local).ToList();
  var online=selected.Where(i=>i.Source==PlanSource.WindowsUpdate).GroupBy(i=>i.Online.Key).Select(g=>g.First()).ToList();
  bool networkApplied=false;
  Action<PlanItem,string> record=(i,result)=>{string key=i.Source==PlanSource.WindowsUpdate?"wu:"+i.Online.Key:i.Device.Id;report.Outcomes[key]=new KeyValuePair<string,string>(i.Name+" · "+Label(i),result);if(i.Network&&AutoOptions.Applied(result))networkApplied=true;state(i,result);};
  // One driver per device: a device already taken by another selected row is not given a second driver in the same run.
  var taken=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var i in packages.Concat(catalogs).Concat(locals).ToList()){if(!taken.Add(i.Device.Id)){packages.Remove(i);catalogs.Remove(i);locals.Remove(i);log("같은 장치의 두 번째 선택은 건너뜁니다: "+i.Name);}}
  if(o.Unattended&&!o.EulaConsent)foreach(var u in online.Where(x=>!x.Online.EulaAccepted).ToList()){online.Remove(u);record(u,"설치 안 함 · 라이선스 동의가 필요해 자동 설치에서 제외");}
  foreach(var u in online.ToList()){var ids=OnlineDrivers.MatchDevices(u.Online.HardwareId,inventory).Select(m=>m.Id).ToList();if(ids.Count==0)ids.Add(u.Device.Id);
   if(ids.Any(taken.Contains)){online.Remove(u);record(u,"설치 안 함 · 같은 장치에 다른 후보가 선택됨");}else foreach(string id in ids)taken.Add(id);}
  foreach(string id in taken)report.Touched.Add(id);
  if(packages.Count+catalogs.Count+locals.Count+online.Count==0)return report;
  {string warn=LocationWarning(packages.Concat(catalogs).Concat(locals).Concat(online).ToList());if(warn!=null){if(o.Confirm==null)log("설치 위치 주의: "+warn.Replace("\n"," "));else if(!o.Confirm(warn)){report.Error="설치 위치 경고로 취소";return report;}}}
  string cache=o.Cache;var roots=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var staged=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var stagedFolders=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  var verified=new List<KeyValuePair<PlanItem,Candidate>>();var catalogReady=new List<KeyValuePair<PlanItem,Candidate>>();var extensions=new Dictionary<string,List<KeyValuePair<CatalogEntry,string>>>(StringComparer.OrdinalIgnoreCase);
  var requested=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var notDone=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var onlineFailures=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  Action<PlanItem,string> skip=(i,why)=>{lock(notDone){if(!notDone.ContainsKey(i.Device.Id))notDone[i.Device.Id]=why;}state(i,"설치 안 함 · "+why);log(i.Name+" · "+why);};
  Exception failure=null,onlineError=null;bool onlineApplied=false;long setupStart=-1;
  try{
   // ---- 1. prepare (cancellable) ----
   foreach(var g in packages.GroupBy(i=>i.Package.Match.Package.Id)){
    token.ThrowIfCancellationRequested();var p=g.First().Package.Match.Package;foreach(var i in g)state(i,"준비 중 · 받기·검증");
    // archive + unpacked copy + some room for Windows' driver store (small eMMC mini PCs fill up quickly)
    {long need=p.Bytes+p.Files.Sum(f=>f.Bytes)*2+SpaceMargin,free=Platform.FreeSpace(cache);if(free<need){foreach(var i in g)skip(i,NoSpace(need,free));continue;}}
    try{roots[p.Id]=Platform.Prepare(p,cache,token,log,phase,o.Offline);}catch(OperationCanceledException){throw;}catch(Exception ex){foreach(var i in g)skip(i,"패키지 준비 실패 · "+ex.Message);}
   }
   if(packages.Count>0){
    var fresh=Platform.Scan();
    foreach(var i in packages){
     token.ThrowIfCancellationRequested();if(notDone.ContainsKey(i.Device.Id))continue;
     try{var d=fresh.FirstOrDefault(x=>String.Equals(x.Id,i.Device.Id,StringComparison.OrdinalIgnoreCase));if(d==null){skip(i,"장치가 분리되었습니다");continue;}
      if(!TierSearch.Reinstallable(d)){var nowMatch=DriverStatus.Match(d,i.Package.Match.Rank);var nowAge=DriverStatus.Age(d,DriverCatalog.ParseDate(i.Package.Match.Driver.DriverDate),i.Package.Match.Driver.DriverVersion);if(nowMatch==MatchKind.Worse||(nowMatch==MatchKind.Same&&nowAge!=AgeKind.Newer)){skip(i,"이미 같거나 더 잘 맞는 드라이버가 설치됨");continue;}}
      phase("Windows 호환성 검사 · "+i.Name);state(i,"호환성 확인");verified.Add(new KeyValuePair<PlanItem,Candidate>(i,Platform.Compatible(d,i.Package.Match,roots[i.Package.Match.Package.Id],token,log)));state(i,"설치 대기");}
     catch(OperationCanceledException){throw;}catch(Exception ex){skip(i,"호환성 검사 실패 · "+ex.Message);}
    }
   }
   foreach(var i in catalogs){
    token.ThrowIfCancellationRequested();Candidate ok=null;string why="카탈로그 후보 없음";state(i,"준비 중 · Microsoft에서 받기");
    foreach(var e in i.Catalog.Options.Count>0?i.Catalog.Options:new List<CatalogEntry>{i.Catalog.Entry}){
     try{{long need=e.Bytes*6+SpaceMargin,free=Platform.FreeSpace(cache);if(e.Bytes>0&&free<need)throw new IOException(NoSpace(need,free));}
      phase("Microsoft에서 받는 중 · "+e.Title);string dir=CatalogLive.Acquire(e,cache,token,log);var best=TierSearch.BestLocal(Platform.Match(i.Device,Backend2.Directories(dir,token,log),token,log));
      // A different package than the one shown is only used when it meets the bar for automatic installs (signed, matches through an ID that names this device).
      if(best!=null&&e!=i.Catalog.Entry&&!(unchecked((uint)best.Rank)<0x80000000u&&DriverCatalog.SpecificMatch(DriverCatalog.IdentifierScore(best.Rank),i.Device.HardwareIds,i.Device.CompatibleIds))){why="다른 후보는 이 장치 전용이 아니라서 자동으로 바꾸지 않음: "+e.Title;log(why);continue;}
      if(best!=null){ok=best;if(e!=i.Catalog.Entry){i.Catalog.Entry=e;log("첫 후보 대신 사용: "+e.Title);}break;}why="Windows 호환성 검사에서 이 장치에 맞는 INF가 없음: "+e.Title;log(why);}
     catch(OperationCanceledException){throw;}catch(Exception ex){why=ex.Message;log("카탈로그 패키지 준비 실패: "+e.Title+" / "+ex.Message);}
    }
    if(ok!=null){
     catalogReady.Add(new KeyValuePair<PlanItem,Candidate>(i,ok));
     // Everything that needs the internet is fetched now: installing a network driver later can drop the connection for a moment.
     var dirs=new List<KeyValuePair<CatalogEntry,string>>();
     foreach(var ext in i.Catalog.Extensions){try{dirs.Add(new KeyValuePair<CatalogEntry,string>(ext,CatalogLive.Acquire(ext,cache,token,log)));}catch(OperationCanceledException){throw;}catch(Exception ex){log("제조사 확장 생략: "+ext.Title+" / "+ex.Message);}}
     extensions[i.Device.Id]=dirs;state(i,"설치 대기");
    }else skip(i,why);
   }
   foreach(var g in locals.GroupBy(i=>i.Local.Path,StringComparer.OrdinalIgnoreCase)){
    token.ThrowIfCancellationRequested();var c=g.First().Local;
    try{phase("USB 드라이버를 PC로 복사 · "+g.First().Name);foreach(var i in g)state(i,"준비 중 · PC로 복사");
     if(!File.Exists(c.Path)||Platform.Hash(c.Path)!=c.Fingerprint)throw new InvalidDataException("검색 이후 INF가 변경되었습니다. 다시 검색하세요: "+c.Path);
     // Two INFs from one folder share one copy.
     string folder=Path.GetDirectoryName(Path.GetFullPath(c.Path)),copy;
     if(stagedFolders.TryGetValue(folder,out copy)){string local=Path.Combine(copy,Path.GetFileName(c.Path));if(!File.Exists(local)||Platform.Hash(local)!=c.Fingerprint)throw new InvalidDataException("USB에서 복사한 INF가 검색 때와 다릅니다. 다시 검색하세요: "+c.Path);staged[c.Path]=local;}
     else{staged[c.Path]=InstallSafety.StageInfFolder(c.Path,c.Fingerprint,Path.Combine(cache,"usb-staging"),Platform.Hash);stagedFolders[folder]=Path.GetDirectoryName(staged[c.Path]);}
     foreach(var i in g)state(i,"설치 대기");}
    catch(OperationCanceledException){throw;}catch(Exception ex){foreach(var i in g)skip(i,"USB 자료 복사 실패 · "+ex.Message);}
   }
   if(o.RestorePoint){
    phase("복원 지점 만드는 중 (1~2분)");string why=Platform.RestorePoint(log);
    if(why!=null){if(o.Confirm==null||RestoreFailureAccepted)log("복원 지점을 만들지 못했지만 계속합니다: "+why);
     else if(!o.Confirm("복원 지점을 만들지 못했어요.\n\n새로 설치한 Windows는 '시스템 보호'가 꺼져 있어서 복원 지점을 만들 수 없는 경우가 많아요."+(o.BackupDir!=null?" 지금 드라이버 백업은 그대로 진행해요.":"")+"\n(Windows가 알려 준 이유: "+why+")\n\n복원 지점 없이 설치를 계속할까요?"))throw new OperationCanceledException("복원 지점 실패 후 취소");
     else RestoreFailureAccepted=true;}
   }
   if(o.BackupDir!=null){
    phase("기존 드라이버 백업 중");token.ThrowIfCancellationRequested();
    try{Platform.Backup(o.BackupDir,log);}
    catch(OperationCanceledException){throw;}
    catch(Exception ex){
     // The restore point is the main way back; a failed export (full disk, pnputil error) is the person's call, not a reason to stop silently.
     if(o.Confirm==null)log("기존 드라이버 백업을 하지 못했지만 계속합니다: "+ex.Message);
     else if(!o.Confirm("기존 드라이버 백업을 하지 못했습니다.\n"+ex.Message+"\n\n백업 없이 설치를 계속할까요?"))throw new OperationCanceledException("드라이버 백업 실패 후 취소");
    }
   }
   token.ThrowIfCancellationRequested();
   // ---- 2. install (no cancelling from here on) ----
   report.Started=true;if(o.Installing!=null)o.Installing();setupStart=InstallSafety.LogLength(SetupApiLog());
   foreach(var g in packages.GroupBy(i=>i.Package.Match.Package.Id).Where(g=>roots.ContainsKey(g.Key))){try{VerifyTree(g.First().Package.Match.Package,roots[g.Key]);}catch(Exception ex){foreach(var i in g)skip(i,"설치 직전 파일 검증 실패 · "+ex.Message);}}
   // One order for all sources: chipset first … (TierSearch.InstallPriority), and network drivers last. A new LAN/Wi-Fi driver resets the
   // connection, so Windows Update (which downloads while it installs) runs before them, and nothing after them needs the internet.
   var steps=new List<KeyValuePair<PlanItem,Action>>();
   foreach(var pair0 in verified){var pair=pair0;steps.Add(new KeyValuePair<PlanItem,Action>(pair.Key,()=>InstallCandidate(pair.Value,requested,report,o,log)));}
   List<Device> now=null;if(locals.Count>0||catalogReady.Count>0){try{now=Platform.Scan();}catch(Exception ex){log("장치 재확인 실패 (설치는 계속): "+ex.Message);}}
   foreach(var i0 in locals){var i=i0;steps.Add(new KeyValuePair<PlanItem,Action>(i,()=>{
    string why=StillWanted(now,i.Local);if(why!=null)throw new SkipException(why);
    string localInf;if(!staged.TryGetValue(i.Local.Path,out localInf)||!File.Exists(localInf))throw new SkipException("USB 자료를 PC로 복사하지 못함");
    var c=i.Local;InstallCandidate(new Candidate{Device=c.Device,Path=localInf,Name=c.Name,Provider=c.Provider,Version=c.Version,Date=c.Date,Fingerprint=c.Fingerprint,Rank=c.Rank},requested,report,o,log);}));}
   foreach(var pair0 in catalogReady){var pair=pair0;steps.Add(new KeyValuePair<PlanItem,Action>(pair.Key,()=>{
    var c=pair.Value;string why=StillWanted(now,c);if(why!=null)throw new SkipException(why);
    InstallCandidate(c,requested,report,o,log);
    foreach(string extra in CatalogLive.CompanionInfs(Path.GetDirectoryName(c.Path),c.Path))AddDriver(extra,"추가 구성요소",report,log);
    List<KeyValuePair<CatalogEntry,string>> dirs;if(extensions.TryGetValue(pair.Key.Device.Id,out dirs))foreach(var ext in dirs)foreach(string inf in DriverCatalog.FilesOf(ext.Value,".inf",SearchOption.AllDirectories))AddDriver(inf,"제조사 확장 · "+ext.Key.Title,report,log);}));}
   Action<bool> run=network=>{
    foreach(var step in steps.Where(x=>x.Key.Network==network&&!notDone.ContainsKey(x.Key.Device.Id)).OrderBy(x=>TierSearch.InstallPriority(x.Key.Device))){
     phase("설치 중 · "+step.Key.Name);state(step.Key,"설치 중");
     try{step.Value();state(step.Key,"설치 요청됨 · 확인 중");}catch(SkipException ex){skip(step.Key,ex.Message);}catch(Exception ex){skip(step.Key,"설치 실패 · "+ex.Message);}
    }
   };
   run(false);
   if(online.Count>0){
    phase("Windows Update 드라이버 "+online.Count+"개 받기·설치");foreach(var u in online)state(u,"Windows Update로 설치 중");
    try{OnlineDrivers.Apply(online.Select(x=>x.Online).ToList(),true,log,phase,(u,why)=>{lock(onlineFailures)onlineFailures[u.Key]=why;log("Windows Update · "+u.Title+" · "+why);});onlineApplied=true;}
    catch(Exception ex){if(steps.Any(x=>x.Key.Network&&!notDone.ContainsKey(x.Key.Device.Id))){log("Windows Update 설치 실패 (네트워크 드라이버 설치는 계속): "+ex.Message);onlineError=ex;}else throw;}
   }
   run(true);
   if(onlineError!=null)throw onlineError;
  }catch(Exception ex){failure=ex;}
  // ---- 3. results ----
  if(setupStart>=0&&o.LogDir!=null){string copy=InstallSafety.CopyLogTail(SetupApiLog(),setupStart,Path.Combine(o.LogDir,"setupapi-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".log"),8L*1024*1024);if(copy!=null)log("Windows 드라이버 설치 기록(setupapi.dev.log)의 이번 설치 부분: "+copy);}
  foreach(string dir in roots.Values){try{Directory.Delete(dir,true);}catch(Exception ex){log("임시 폴더 정리 실패: "+ex.Message);}}
  foreach(string dir in stagedFolders.Values){try{Directory.Delete(dir,true);}catch(Exception ex){log("USB 복사본 정리 실패: "+ex.Message);}}
  phase("설치 결과 확인 중");
  try{report.After=Platform.Scan();report.Scanned=true;}catch(Exception ex){log("장치 재확인 실패: "+ex.Message);if(failure==null)failure=ex;}
  Func<PlanItem,string,string> outcome=(i,target)=>{
   string why;if(notDone.TryGetValue(i.Device.Id,out why))return "설치 안 함 · "+why;
   var after=report.Scanned?report.After.FirstOrDefault(x=>String.Equals(x.Id,i.Device.Id,StringComparison.OrdinalIgnoreCase)):null;
   string result=PackageOutcome.Evaluate(report.Scanned,after!=null,after==null?-1:after.Problem,after==null?null:after.Version,target,requested.Contains(i.Device.Id),report.Reboot,failure!=null);
   log(i.Name+" / "+Label(i)+" / "+result+" / 목표 "+target+" / 설치 후 "+(after==null?"확인 불가":after.Version));return result;
  };
  foreach(var i in packages)record(i,outcome(i,i.Package.Match.Driver.DriverVersion));
  foreach(var i in catalogs){var ready=catalogReady.FirstOrDefault(p=>p.Key==i).Value;record(i,outcome(i,ready==null?i.Catalog.Entry.Version:ready.Version));}
  foreach(var i in locals)record(i,outcome(i,i.Local.Version));
  foreach(var u in online){
   var linked=report.Scanned?OnlineDrivers.MatchDevices(u.Online.HardwareId,report.After):new List<Device>();bool fixedNow=linked.Count>0&&linked.All(x=>x.Problem==0);string why;
   record(u,onlineFailures.TryGetValue(u.Online.Key,out why)?"설치 안 함 · "+why:!onlineApplied?(failure!=null?"중단 · 설치 요청 전":"설치 요청 안 됨"):fixedNow?"적용 확인":report.Reboot?"재부팅 후 확인 필요":"설치 요청 완료 · 다시 검색으로 확인");
  }
  if(failure!=null){report.Error=failure is OperationCanceledException?"취소됨 · "+failure.Message:failure.Message;log("중단 원인: "+failure);}
  report.NetworkInstalled=networkApplied&&report.Scanned&&report.After.Any(x=>TierSearch.IsNetworkDevice(x)&&x.Problem==0);
  return report;
 }
 const long SpaceMargin=300L*1024*1024;
 static string NoSpace(long need,long free){return "디스크 공간 부족 · 약 "+Math.Ceiling(need/1073741824.0*10)/10+"GB 필요, 남은 공간 "+Math.Floor(free/1073741824.0*10)/10+"GB";}
 /// <summary>Stage the package (pnputil /add-driver) and install that exact INF on this device (DiInstallDevice); a restart request is remembered.</summary>
 static void InstallCandidate(Candidate c,HashSet<string> requested,InstallReport report,InstallOptions o,Action<string> log){
  if(!File.Exists(c.Path)||Platform.Hash(c.Path)!=c.Fingerprint)throw new InvalidDataException("INF가 변경되었습니다");
  int code=Platform.Run(Platform.Pnp(),"/add-driver "+Platform.Quote(c.Path),log);
  if(code!=0&&code!=3010&&code!=259)log("드라이버 저장소 추가 경고 (코드 "+code+") · 장치 설치는 계속 시도합니다");
  lock(requested)requested.Add(c.Device.Id);
  if(Platform.Install(c,o.Unattended)){report.Reboot=true;log("재부팅이 필요합니다.");}
 }
 /// <summary>Companion INF (extension, software component): pnputil installs it on every device it applies to. 259 = nothing applied, not an error.</summary>
 static void AddDriver(string inf,string what,InstallReport report,Action<string> log){int x=Platform.Run(Platform.Pnp(),"/add-driver "+Platform.Quote(inf)+" /install",log);if(x==3010){report.Reboot=true;log("재부팅이 필요합니다.");}else if(x!=0&&x!=259)log(what+" 설치 경고 ("+x+"): "+Path.GetFileName(inf));}
}
/// <summary>An install step that is not needed any more (not a failure): the reason is shown as "설치 안 함 · reason".</summary>
sealed class SkipException : Exception {public SkipException(string why):base(why){}}
}
