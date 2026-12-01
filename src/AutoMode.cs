// Installing, from the big button and from the command line (--auto / --auto-preview).
// One confirmation, then rounds of: install the checked drivers → look again → install what only appeared now (chipset, graphics and audio
// drivers bring up new child devices) — at most MaxRounds, and a round that would install exactly the same items again stops the loop.
// Rules of the loop:
//  * only drivers the normal rules select (missing / better match, signed, device-specific ID), plus what the person checked in the list;
//  * Windows' own warning for an unsigned driver is never clicked away; licence terms are accepted only by the person (dialog), never on
//    their behalf;
//  * "preview" runs the whole search and writes the report without installing anything.
// Exit code of a command-line run (SDIO-style, for scripts): bits 0-15 installed, bits 16-28 not installed, bit 29 error, bit 30 restart needed.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SellingPoint {
public sealed partial class MainForm {
 async Task InstallClicked(){
  if(busy||result==null)return;grid.EndEdit();
  var picked=rows.Where(i=>i.Selected&&i.Source!=PlanSource.None&&String.IsNullOrEmpty(i.State)).ToList();if(picked.Count==0)return;
  var text=new StringBuilder();text.AppendLine("드라이버 "+picked.Count+"개를 설치합니다.");text.AppendLine();
  foreach(var i in picked.Take(8))text.AppendLine("· "+i.Name+" → "+(i.Version.Length>0?i.Version:i.Title));if(picked.Count>8)text.AppendLine("· … 외 "+(picked.Count-8)+"개");
  text.AppendLine();
  if(optRestore)text.AppendLine("· 설치 전에 복원 지점을 만들어요 (문제가 생기면 되돌릴 수 있어요).");
  text.AppendLine("· 설치 후 새로 나타나는 장치도 이어서 찾아 설치해요 (최대 3번).");
  text.AppendLine("· 끝나면 재부팅이 필요한지 알려 드려요. 설치 중에는 창을 닫지 마세요.");
  text.AppendLine();text.Append("시작할까요?");
  if(!Ask(text.ToString(),"드라이버 설치",false))return; // "아니요" is the default: a held Enter key must not start an install
  // Licence terms of Windows Update items are the person's decision: shown here, never accepted on their behalf.
  bool eula=true;var terms=picked.Where(i=>i.Source==PlanSource.WindowsUpdate&&!i.Online.EulaAccepted).ToList();
  if(terms.Count>0&&!ConfirmTerms(terms)){foreach(var i in terms){i.Selected=false;userOff.Add(i.Device.Id);}eula=false;picked=picked.Except(terms).ToList();Render();if(picked.Count==0)return;}
  string report=await FullAuto(new AutoOptions{Install=true},true,eula);
  if(report!=null)Finish(report,true);
 }
 bool ConfirmTerms(List<PlanItem> items){
  using(var dialog=new Form{Text="사용 조건 확인 · Windows Update 드라이버",Width=Math.Min(760,Screen.FromControl(this).WorkingArea.Width),Height=Math.Min(560,Screen.FromControl(this).WorkingArea.Height),Font=Font,StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false}){
   var text=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Color.White};
   text.Text="아래 드라이버는 설치 전에 사용 조건 동의가 필요합니다. 내용을 확인하세요. 동의하지 않으면 이 항목만 빼고 설치합니다.\r\n\r\n"+String.Join("\r\n\r\n",items.Select(i=>i.Online.Title+"\r\n공급자: "+i.Online.Provider+"\r\n"+i.Online.EulaText));
   var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(6)};
   var no=new Button{Text="동의 안 함 (이 항목 빼기)",DialogResult=DialogResult.Cancel,AutoSize=true,Padding=new Padding(8)};var yes=new Button{Text="동의하고 설치",DialogResult=DialogResult.OK,AutoSize=true,Padding=new Padding(8)};
   bottom.Controls.Add(no);bottom.Controls.Add(yes);dialog.Controls.Add(text);dialog.Controls.Add(bottom);dialog.CancelButton=no;
   FitDpi(dialog,this);return dialog.ShowDialog(this)==DialogResult.OK;
  }
 }
 /// <summary>The install loop. <paramref name="useList"/>: the first round installs what is checked in the list now (button); otherwise it searches first.</summary>
 async Task<string> FullAuto(AutoOptions o,bool useList,bool eulaConsent){
  var report=new StringBuilder();bool error=false,anyReboot=false;var seen=new HashSet<string>();int wouldInstall=0;
  var outcomes=new Dictionary<string,KeyValuePair<string,string>>(StringComparer.OrdinalIgnoreCase);var touched=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  var startIds=new HashSet<string>((result!=null?result.Inventory:new List<Device>()).Select(d=>d.Id),StringComparer.OrdinalIgnoreCase);
  report.AppendLine("셀링포인트 드라이버 도우미 "+Diagnostics.AppVersionText+" · "+(o.Install?"드라이버 설치":"점검만 (설치 안 함)")+" · "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  report.AppendLine("PC: "+(pcName.Length>0?pcName:"(이름 없음)")+(String.IsNullOrEmpty(detectedModel)?"":" · 등록 모델 "+detectedModel)+" / Windows "+Environment.OSVersion.Version);report.AppendLine();
  for(int round=1;round<=o.MaxRounds;round++){
   if(round>1||!useList||result==null){
    if(!await Search(true)){if(lastWorkCancelled){lastStopped=true;report.AppendLine(round+"회차: 검색을 멈췄습니다");}else{report.AppendLine(round+"회차: 검색 실패 · 작업 기록 확인");error=true;}break;}
    if(result.Online==false&&round>1&&outcomes.Count>0)Log("인터넷 없이 이어서 찾습니다.");
   }
   if(round==1&&startIds.Count==0)foreach(var d in result.Inventory)startIds.Add(d.Id);
   var picked=rows.Where(i=>i.Selected&&i.Source!=PlanSource.None&&String.IsNullOrEmpty(i.State)).ToList();
   bool consent=eulaConsent&&round==1;
   if(!consent)foreach(var i in picked.Where(x=>x.Source==PlanSource.WindowsUpdate&&!x.Online.EulaAccepted).ToList()){picked.Remove(i);i.Selected=false;report.AppendLine("  건너뜀 (사용 조건 동의 필요): "+i.Name+" · "+i.Title);}
   report.AppendLine(round+"회차: 설치 대상 "+picked.Count+"개"+(result.Online?"":" (인터넷 없음 · USB 드라이버)"));
   foreach(var i in picked)report.AppendLine("  · "+i.Name+" → "+i.Title+" "+i.Version+" · "+i.Origin);
   foreach(var i in result.Unresolved)report.AppendLine("  찾지 못함: "+i.Name+" · "+i.Note);
   if(picked.Count==0)break;
   string key=String.Join("|",picked.Select(i=>i.Key).OrderBy(x=>x,StringComparer.Ordinal));
   if(!seen.Add(key)){report.AppendLine("  같은 항목이 다시 선택되어 반복을 멈춥니다 (이전 회차에 적용되지 않음 · 작업 기록 확인).");break;}
   if(!o.Install){wouldInstall=picked.Count;break;}
   var rep=await InstallRound(picked,consent,o.Install&&StartAuto!=null);
   if(rep==null){error=true;report.AppendLine("  설치가 시작되지 않았습니다 · 작업 기록 확인");break;}
   if(!rep.Started&&rep.Error!=null){
    // Stopped (중지, or "아니요" to a question) or failed before anything was installed: no further rounds, nothing counted.
    lastStopped=rep.Error.StartsWith("취소됨")||rep.Error.StartsWith("설치 위치 경고로 취소");if(!lastStopped)error=true;
    report.AppendLine("  설치 전에 멈췄습니다 (아무것도 설치하지 않음): "+rep.Error);break;
   }
   if(rep.Error!=null){error=true;report.AppendLine("  설치 중단: "+rep.Error);}
   anyReboot|=rep.Reboot;foreach(string id in rep.Touched)touched.Add(id);
   foreach(var kv in rep.Outcomes){outcomes[kv.Key]=kv.Value;report.AppendLine("    "+kv.Value.Key+" · "+Display(kv.Value.Value));}
   report.AppendLine("  결과: 설치 완료 "+rep.Applied+"개 · 설치 안 함 "+rep.NotApplied+"개"+(rep.Reboot?" · 재부팅 필요":""));
   if(rep.Error!=null&&rep.Outcomes.Count==0)break;
   if(rep.Reboot){report.AppendLine("  재부팅 후 다시 실행하면 남은 드라이버를 이어서 찾습니다.");break;}
   if(!result.Online&&rep.NetworkInstalled){
    bool online=await Task.Run(()=>SearchEngine.OnlineCheck());
    if(!online){report.AppendLine("  네트워크 드라이버를 설치했습니다. 인터넷(와이파이)에 연결되면 나머지를 이어서 찾습니다.");waitingForNetwork=true;break;}
   }
  }
  // devices of this run that only start after a restart (codes 14/21/38/47) count as "restart needed" too
  var waiting=result==null?new List<Device>():result.Inventory.Where(d=>TierSearch.RestartFixes(d.Problem)&&(touched.Contains(d.Id)||!startIds.Contains(d.Id))).ToList();
  if(o.Install&&waiting.Count>0){anyReboot=true;report.AppendLine("재부팅해야 시작되는 장치: "+String.Join(" / ",waiting.Select(TierSearch.FriendlyName)));}
  int installed=outcomes.Values.Count(x=>AutoOptions.Applied(x.Value)),notInstalled=outcomes.Count-installed;
  report.AppendLine();report.AppendLine("합계 (장치별 마지막 결과): 설치 완료 "+installed+"개 · 설치 안 함 "+notInstalled+"개"+(anyReboot?" · 재부팅 필요":"")+(error?" · 오류 있음":""));
  AutoExitCode=AutoOptions.ExitCode(installed,notInstalled,anyReboot,error);rebootPending|=anyReboot&&o.Install;
  lastInstalled=installed;lastNotInstalled=notInstalled;lastError=error;lastOutcomes=outcomes;
  string path=Path.Combine(Path.GetDirectoryName(logPath),"auto-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+(o.Install?"":"-preview")+".txt");
  try{File.WriteAllText(path,report.ToString(),new UTF8Encoding(true));Log("보고서: "+path);}catch(Exception ex){Log("보고서 저장 실패: "+ex.Message);}
  if(!o.Install)SetStatus("점검을 마쳤어요 · 자동으로 설치될 항목 "+wouldInstall+"개","아무것도 설치하지 않았어요. 보고서: "+path);
  return path;
 }
 int lastInstalled,lastNotInstalled;bool lastError,waitingForNetwork,lastStopped;
 /// <summary>Last result per device of the finished run (key: device ID, or "wu:"+update key for Windows Update rows).</summary>
 Dictionary<string,KeyValuePair<string,string>> lastOutcomes=new Dictionary<string,KeyValuePair<string,string>>(StringComparer.OrdinalIgnoreCase);
 /// <summary>One install run of the checked items with live status in the list.</summary>
 async Task<InstallReport> InstallRound(List<PlanItem> picked,bool eulaConsent,bool commandLine){
  InstallReport rep=null;var inventory=result.Inventory;bool offline=!result.Online;
  string backup=optBackup&&(DateTime.UtcNow-lastBackupUtc).TotalHours>=2?Path.Combine(state,"Backups",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")):null;
  var o=new InstallOptions{Unattended=true,EulaConsent=eulaConsent,RestorePoint=optRestore,Offline=offline,BackupDir=backup,Cache=cache,LogDir=Path.GetDirectoryName(logPath),
   Confirm=commandLine?(Func<string,bool>)null:(q=>(bool)Invoke((Func<bool>)(()=>Ask(q,"계속할까요?",false)))),
   // From here on nothing may interrupt the install: no 중지, the window cannot be closed (FormClosing checks cancellable).
   Installing=()=>{cancellable=false;Ui(()=>{stopButton.Visible=false;statusBig.Text="드라이버를 설치하고 있어요";});}};
  int total=picked.Count,done=0;
  SetStatus("드라이버를 설치하고 있어요","준비 중 · 받기와 검증은 중지할 수 있어요");installButton.Text="설치 중";HideBanner();
  await Work("드라이버 설치",true,async token=>{
   rep=await Task.Run(()=>InstallEngine.Run(picked,inventory,o,token,Log,s=>{SetPhase(s);if(s.StartsWith("설치 중"))Ui(()=>{statusBig.Text="드라이버를 설치하고 있어요 ("+Math.Min(total,++done)+"/"+total+")";});},UpdateItem));
  },true);
  if(rep!=null&&backup!=null&&rep.Started)lastBackupUtc=DateTime.UtcNow;
  if(rep!=null&&rep.Scanned){result.Inventory=rep.After;}
  return rep;
 }
 /// <summary>After an install from the button: result line, restart offer, or continue with the internet once Wi-Fi is connected.</summary>
 void Finish(string reportPath,bool fromButton){
  string summary="설치 완료 "+lastInstalled+"개"+(lastNotInstalled>0?" · 설치 안 함 "+lastNotInstalled+"개":"")+(lastError?" · 일부 오류":"");
  Func<Button> reportButton=()=>BannerButton("결과 보고서 보기",()=>SystemTools.Open("notepad.exe","\""+reportPath+"\""));
  if(lastStopped){
   lastStopped=false;
   // rows that were only being prepared can be installed again right away
   foreach(var i in rows)if(i.State!=null&&(i.State.StartsWith("준비 중")||i.State.StartsWith("호환성 확인")||i.State.StartsWith("설치 대기")||i.State.StartsWith("중단 · 설치 요청 전")||i.State.StartsWith("Windows Update로 설치 중")||i.State=="설치 요청 안 됨"))i.State=null;
   Render();
   SetStatus(lastInstalled>0?"설치를 중간에 멈췄어요":"설치를 멈췄어요",lastInstalled>0?summary:"아무것도 설치하지 않았어요. 다시 설치하려면 초록 버튼을 누르세요.");
   if(rebootPending)ShowRebootBanner();else HideBanner();
   return;
  }
  // A device whose install did not go through and that the next search listed again: unchecked, with the reason, instead of looking brand new
  // ("설치 예정") as if nothing had happened. Checking the row tries again.
  int failedRows=0;
  foreach(var i in rows.Where(x=>x.Source!=PlanSource.None&&String.IsNullOrEmpty(x.State))){
   KeyValuePair<string,string> last;string key=i.Source==PlanSource.WindowsUpdate?"wu:"+i.Online.Key:i.Device.Id;
   if(!lastOutcomes.TryGetValue(key,out last)||AutoOptions.Applied(last.Value)||last.Value.StartsWith("중단 · 설치 요청 전")||last.Value.StartsWith("설치 요청 안 됨"))continue; // not started is not a failure of this device
   i.Selected=false;i.Hint="지난 설치 실패 · 다시 하려면 체크";i.Note=Display(last.Value);failedRows++;
  }
  if(failedRows>0)Render();
  if(rebootPending){SetStatus("재부팅하면 설치가 마무리돼요",summary);ShowRebootBanner();return;}
  if(waitingForNetwork){waitingForNetwork=false;SetStatus("랜·와이파이 드라이버를 설치했어요",summary);
   ShowBanner(InfoBack,InfoInk,"와이파이에 연결하면 나머지 드라이버를 인터넷으로 이어서 찾을게요. (유선 랜이면 랜선을 꽂으세요.) 연결되면 자동으로 다시 찾아요.",BannerButton("와이파이 연결",Connectivity.OpenWifiList,true),BannerButton("다시 검색",()=>Fire(()=>Search())));
   ArmNetTimer();return;}
  bool clean=lastNotInstalled==0&&!lastError;
  var makers=result!=null&&result.Online&&!result.OnlineFailed?InstallSafety.VendorTools(result.Unresolved.Select(i=>i.Device)):new List<VendorTool>();
  int left=result!=null&&result.Online?result.Unresolved.Count:0,others=left-makers.Sum(v=>v.Devices);
  // Optional: AMD's settings app (the helper installs drivers only). Needs internet; AMD's tool is downloaded and run by the person on amd.com.
  bool amdTool=makers.Any(v=>v.Vendor=="AMD");
  string appTip=result!=null&&result.Online?InstallSafety.AmdSoftwareTip(InstallSafety.AmdGraphics(result.Inventory),Platform.AmdSoftwareInstalled(),amdTool,InstallSafety.AmdGraphicsDriverDate(result.Inventory)):null;
  var buttons=new List<Button>();
  if(left>0){
   // Not finished yet: devices are still without a driver. The headline says so and the next step is the highlighted button.
   SetStatus("드라이버 "+lastInstalled+"개를 설치했어요 · "+left+"개가 남았어요",summary);
   string text="남은 장치 "+left+"개는 Microsoft 서버에 드라이버가 없어요."+(makers.Count>0?" "+String.Join(" ",makers.Select(v=>v.Sentence)):"")+(amdTool&&appTip!=null?" "+appTip:"")
    +(others>0?(makers.Count>0?" 그 밖의 ":" ")+others+"개는 목록에서 오른쪽 클릭 → 'Microsoft 카탈로그에서 찾아보기'로 확인하거나 PC 제조사 홈페이지를 확인하세요.":"");
   buttons.AddRange(makers.Take(2).Select((v,n)=>BannerButton(v.Button,()=>SystemTools.Open(v.Page),n==0)));buttons.Add(reportButton());
   ShowBanner(makers.Count>0?InfoBack:WarnBack,makers.Count>0?InfoInk:WarnInk,text,buttons.ToArray());return;
  }
  SetStatus(clean?"설치를 마쳤어요":"설치를 마쳤어요 · 일부는 설치하지 못했어요",summary);
  if(!clean){
   var failed=reportButton();Style(failed,true);failed.Padding=new Padding(10,4,10,4);
   ShowBanner(WarnBack,WarnInk,"설치하지 못한 장치가 있어요. 목록에서 다시 체크해서 한 번 더 설치해 보고, 계속 안 되면 결과 보고서를 확인하세요.",failed);return;
  }
  buttons.Add(reportButton());if(appTip!=null)buttons.Add(BannerButton(InstallSafety.AmdButton,()=>SystemTools.Open(InstallSafety.AmdPage)));
  ShowBanner(OkBack,OkInk,"설치 결과: "+summary+"."+(appTip!=null?" "+appTip:""),buttons.ToArray());
 }
 void ShowRebootBanner(){ShowBanner(OkBack,OkInk,"드라이버 설치를 마치려면 재부팅이 필요해요. 재부팅한 뒤 이 프로그램을 한 번 더 실행해 주세요. 남은 드라이버가 있는지 확인해요. (다른 프로그램의 작업은 먼저 저장하세요.)",BannerButton("지금 재부팅",()=>Reboot(),true));}
 void Reboot(){
  if(busy){Inform("지금은 작업 중이에요. 끝난 뒤에 재부팅하세요.","재부팅");return;}
  try{Log("사용자가 재부팅을 선택했습니다 (15초 후).");SystemTools.Reboot(15);SetStatus("15초 뒤 재부팅해요","열려 있는 작업을 저장하세요");
   ShowBanner(InfoBack,InfoInk,"곧 재부팅해요. 재부팅한 뒤 이 프로그램을 한 번 더 실행해 주세요.",BannerButton("재부팅 취소",()=>{try{SystemTools.CancelReboot();Log("재부팅을 취소했습니다.");}catch(Exception ex){Log("재부팅 취소 실패: "+ex.Message);}SetStatus("재부팅을 취소했어요","준비되면 아래 버튼으로 재부팅하세요");ShowRebootBanner();}));}
  catch(Exception ex){MessageBox.Show(this,"재부팅 명령을 실행하지 못했어요: "+ex.Message+"\n직접 재부팅하세요.","재부팅");}
 }
 /// <summary>Command-line run (--auto / --auto-preview): no dialogs; optional restart and close at the end.</summary>
 async Task RunCommandLineAuto(AutoOptions o){
  string path=await FullAuto(o,false,false);
  if(path!=null&&o.Install)Finish(path,false);
  if(o.Install&&o.Reboot&&rebootPending){Log("자동 모드 · --reboot: 30초 후 재부팅합니다 (shutdown /a 로 취소).");try{SystemTools.Reboot(30);}catch(Exception ex){Log("재부팅 명령 실패: "+ex.Message);}}
  if(o.Close)Close();
 }
}
}
