// 더보기 menu, the right-click menu of a row, and the small dialogs behind them. Everything that is not needed to install drivers lives here.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SellingPoint {
public sealed partial class MainForm {
 ToolStripMenuItem Item(string text,Action click,bool enabled=true){var i=new ToolStripMenuItem(text){Enabled=enabled};i.Click+=(s,e)=>{try{click();}catch(Exception ex){Log(ex.ToString());MessageBox.Show(this,ex.Message,text);}};return i;}
 ToolStripMenuItem Check(string text,bool value,Action<bool> set){var i=new ToolStripMenuItem(text){Checked=value,CheckOnClick=true};i.CheckedChanged+=(s,e)=>set(i.Checked);return i;}
 internal ContextMenuStrip lastMenu;
 void ShowMoreMenu(){
  var m=new ContextMenuStrip{Font=Font};lastMenu=m;bool expert=(Control.ModifierKeys&Keys.Shift)!=0;
  m.Items.Add(Item("다시 검색  (F5)",()=>Fire(()=>Search()),Idle));
  m.Items.Add(Item("드라이버 폴더 추가… (받아 둔 제조사 드라이버)",()=>Fire(()=>AddFolder()),Idle));
  m.Items.Add(Item("이 PC 장치 목록을 USB에 저장 (다른 PC에서 받기)",()=>Fire(()=>SaveDeviceList()),Idle));
  if(result!=null&&InstallSafety.AmdGraphics(result.Inventory))m.Items.Add(Item(InstallSafety.AmdButton+" (최신 그래픽 드라이버·설정 앱 · AMD 공식 사이트)",()=>SystemTools.Open(InstallSafety.AmdPage)));
  m.Items.Add(new ToolStripSeparator());
  var options=new ToolStripMenuItem("설치 옵션");
  options.DropDownItems.Add(Check("설치 전에 복원 지점 만들기 (권장)",optRestore,v=>optRestore=v));
  options.DropDownItems.Add(Check("설치 전에 지금 드라이버 백업 (권장)",optBackup,v=>optBackup=v));
  options.DropDownItems.Add(Check("정상 장치도 새 버전으로 업데이트 (다른 계열 드라이버 포함)",optNewer,v=>{optNewer=v;if(Idle)Fire(()=>Search());}));
  m.Items.Add(options);
  var tools=new ToolStripMenuItem("Windows 도구");string sys=Environment.GetFolderPath(Environment.SpecialFolder.System);
  tools.DropDownItems.Add(Item("장치 관리자",()=>SystemTools.Open(Path.Combine(sys,"devmgmt.msc"))));
  tools.DropDownItems.Add(Item("시스템 복원 (설치 전 상태로 되돌리기)",()=>SystemTools.Open(Path.Combine(sys,"rstrui.exe"))));
  if(expert){
   tools.DropDownItems.Add(Item("와이파이 연결",Connectivity.OpenWifiList));
   tools.DropDownItems.Add(Item("Windows 업데이트 · 선택적 업데이트(드라이버)",()=>SystemTools.Open("ms-settings:windowsupdate-optionalupdates")));
   tools.DropDownItems.Add(Item("지금 복원 지점 만들기",()=>Fire(()=>ManualRestorePoint()),Idle));
  }
  m.Items.Add(tools);
  m.Items.Add(Item("작업 기록 보기",ShowLog));
  m.Items.Add(Item("문제 신고용 정보 저장… (제작자에게 보내기)",()=>Fire(()=>SaveSupportZip(null)),Idle));
  if(result!=null&&result.Ignored>0)m.Items.Add(Item("숨긴 장치 "+result.Ignored+"개 · 목록 열기 (줄을 지우면 다시 표시)",OpenIgnoreList));
  // Expert and maintainer entries (all devices, model registration, preview report, DB feed): only with Shift held, so the menu stays short for everyone else.
  if(expert){
   m.Items.Add(new ToolStripSeparator());
   m.Items.Add(Item("전체 장치 보기",ShowAllDevices,result!=null));
   var dev=new ToolStripMenuItem("제작자 도구");
   dev.DropDownItems.Add(Item("모델 장치 자료 추출 (모델 DB 등록용)",()=>Fire(()=>ExportModelData()),Idle));
   dev.DropDownItems.Add(Item("점검만 하기 (설치 안 함 · 보고서)",()=>Fire(()=>PreviewRun()),Idle));
   dev.DropDownItems.Add(Item("제작자 점검 자료 저장… (비밀번호)",()=>Fire(()=>SaveMaintainerZip()),Idle));
   dev.DropDownItems.Add(Item("DB 갱신 연결 설정…",()=>Fire(()=>ConfigureFeed()),Idle));
   dev.DropDownItems.Add(Item("DB 갱신 연결 해제",()=>{string c=Path.Combine(state,"update-source.json");if(File.Exists(c))File.Delete(c);Fire(()=>Search());},Idle&&File.Exists(Path.Combine(state,"update-source.json"))));
   dev.DropDownItems.Add(Item("숨긴 장치 목록 열기",OpenIgnoreList));
   m.Items.Add(dev);
  }
  m.Items.Add(new ToolStripSeparator());
  m.Items.Add(Item("도움말 (사용 설명서)",()=>{string f=Path.Combine(app,"README-KO.txt");if(File.Exists(f))SystemTools.Open("notepad.exe","\""+f+"\"");}));
  m.Show(moreButton,new Point(0,moreButton.Height));
 }
 void ShowRowMenu(PlanItem item){
  var m=new ContextMenuStrip{Font=Font};var d=item.Device;
  if(item.Alternatives.Count>0){
   var alt=new ToolStripMenuItem("다른 드라이버로 바꾸기");
   foreach(var a in item.Alternatives){var other=a;alt.DropDownItems.Add(Item(other.Origin+" · "+other.Title+" "+other.Version+(other.Auto?"":" (직접 선택)"),()=>Swap(item,other),Idle&&String.IsNullOrEmpty(item.State)));}
   m.Items.Add(alt);m.Items.Add(new ToolStripSeparator());
  }
  string page=InstallSafety.VendorDriverPage(d);string maker=InstallSafety.VendorName(d);
  if(page!=null)m.Items.Add(Item(maker+" 공식 드라이버 페이지 열기",()=>SystemTools.Open(page)));
  m.Items.Add(Item("Microsoft 카탈로그에서 찾아보기",()=>SystemTools.Open(InstallSafety.CatalogSearchUrl((d.HardwareIds??new string[0]).FirstOrDefault()??"")),(d.HardwareIds??new string[0]).Length>0));
  // For support and the maintainer (Shift + right-click): IDs, the installed INF, hiding a device.
  if((Control.ModifierKeys&Keys.Shift)!=0){
   m.Items.Add(new ToolStripSeparator());
   m.Items.Add(Item("하드웨어 ID 복사",()=>Clipboard.SetText(String.Join(Environment.NewLine,(d.HardwareIds??new string[0]).Concat(d.CompatibleIds??new string[0])))));
   string inf=InstalledInf(d);m.Items.Add(Item("지금 드라이버 INF 위치 열기",()=>SystemTools.Open("explorer.exe","/select,\""+inf+"\""),inf!=null));
   m.Items.Add(Item("이 장치를 목록에서 숨기기",()=>{if((d.HardwareIds??new string[0]).Length==0)return;if(MessageBox.Show(this,item.Name+"\n\n이 장치를 목록에서 숨깁니다. 다시 보려면 더보기 → '숨긴 장치 · 목록 열기'에서 그 줄을 지우세요.","장치 숨기기",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;InstallSafety.AddIgnore(Path.Combine(state,"hwid-ignore.txt"),d.HardwareIds[0],item.Name);Fire(()=>Search());},Idle));
  }
  m.Show(Cursor.Position);
 }
 void Swap(PlanItem current,PlanItem other){
  int index=rows.IndexOf(current);if(index<0)return;
  other.Alternatives=current.Alternatives.Where(x=>x!=other).Concat(new[]{current}).ToList();current.Alternatives=new List<PlanItem>();
  other.Selected=true;rows[index]=other;userOff.Remove(other.Device.Id);Render();
 }
 static string InstalledInf(Device d){
  if(d==null||String.IsNullOrWhiteSpace(d.Inf))return null;string name=Path.GetFileName(d.Inf.Trim());if(!name.EndsWith(".inf",StringComparison.OrdinalIgnoreCase))return null;
  string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"INF",name);return File.Exists(path)?path:null;
 }
 void OpenIgnoreList(){string f=Path.Combine(state,"hwid-ignore.txt");if(!File.Exists(f)){Directory.CreateDirectory(state);File.WriteAllText(f,"# 셀링포인트 드라이버 도우미 · 숨긴 장치 (하드웨어 ID 한 줄에 하나). 줄을 지우면 다시 표시됩니다.\r\n",Encoding.UTF8);}SystemTools.Open("notepad.exe","\""+f+"\"");}
 async Task AddFolder(){
  string folder;using(var d=new FolderBrowserDialog{Description="제조사 홈페이지에서 받아 압축을 푼 드라이버 폴더 (INF 파일이 들어 있는 폴더)"}){if(d.ShowDialog(this)!=DialogResult.OK)return;folder=d.SelectedPath;}
  if(!extraFolders.Contains(folder,StringComparer.OrdinalIgnoreCase))extraFolders.Add(folder);Log("드라이버 폴더 추가: "+folder);await Search();
 }
 async Task ManualRestorePoint(){string why=null;if(await Work("복원 지점 만들기",false,async t=>{why=await Task.Run(()=>SystemTools.ManualRestorePoint(Log));}))MessageBox.Show(this,why??"복원 지점을 만들었어요.","복원 지점");}
 async Task PreviewRun(){
  if(MessageBox.Show(this,"설치하지 않고, 자동 설치가 무엇을 설치할지 보고서만 만들어요.\n(검색 중 작은 드라이버 패키지는 확인을 위해 내려받을 수 있어요.)\n\n시작할까요?","점검만 하기",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  string path=await FullAuto(new AutoOptions{Install=false},false,false);if(path!=null)SystemTools.Open("notepad.exe","\""+path+"\"");
 }
 void ShowAllDevices(){
  using(var f=new Form{Text="전체 장치 ("+result.Inventory.Count+"개)",Width=Math.Min(980,Screen.FromControl(this).WorkingArea.Width),Height=Math.Min(640,Screen.FromControl(this).WorkingArea.Height),Font=Font,StartPosition=FormStartPosition.CenterParent}){
   var g=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Color.White,SelectionMode=DataGridViewSelectionMode.FullRowSelect,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize};
   foreach(string c in new[]{"장치","상태","드라이버","버전","하드웨어 ID"})g.Columns.Add(c,c);
   foreach(var d in result.Inventory.OrderByDescending(x=>TierSearch.NeedsDriver(x)).ThenByDescending(x=>x.Problem!=0).ThenBy(TierSearch.FriendlyName)){
    string st=TierSearch.NeedsDriver(d)?(TierSearch.GenericLabel(d)??"드라이버 없음"):d.Problem!=0?TierSearch.ProblemText(d.Problem):TierSearch.InboxDriver(d)?"정상 · Windows 기본 드라이버":"정상 · 제조사 드라이버";
    int i=g.Rows.Add(TierSearch.FriendlyName(d),st,Path.GetFileName(d.Inf??""),d.Version,String.Join("; ",d.HardwareIds??new string[0]));if(TierSearch.NeedsDriver(d))g.Rows[i].DefaultCellStyle.ForeColor=Red;}
   f.Controls.Add(g);FitDpi(f,this);f.ShowDialog(this);
  }
 }
 void ShowLog(){
  string text="";lock(logLock){try{using(var s=new FileStream(logPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){if(s.Length>1024*1024)s.Seek(-1024*1024,SeekOrigin.End);using(var r=new StreamReader(s,Encoding.UTF8))text=r.ReadToEnd();}}catch{}}
  using(var f=new Form{Text="작업 기록",Width=Math.Min(960,Screen.FromControl(this).WorkingArea.Width),Height=Math.Min(620,Screen.FromControl(this).WorkingArea.Height),Font=Font,StartPosition=FormStartPosition.CenterParent}){
   var box=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,Dock=DockStyle.Fill,Font=new Font("Consolas",9f),Text=text,BackColor=Color.White};
   var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(6)};
   var close=new Button{Text="닫기",DialogResult=DialogResult.Cancel,AutoSize=true,Padding=new Padding(6)};var open=new Button{Text="기록 폴더 열기",AutoSize=true,Padding=new Padding(6)};open.Click+=(s,e)=>SystemTools.Open("explorer.exe","\""+Path.GetDirectoryName(logPath)+"\"");
   bar.Controls.Add(close);bar.Controls.Add(open);f.Controls.Add(box);f.Controls.Add(bar);f.CancelButton=close;f.Shown+=(s,e)=>{box.SelectionStart=box.TextLength;box.ScrollToCaret();};FitDpi(f,this);f.ShowDialog(this);
  }
 }
 /// <summary>Device list + redacted log as a ZIP the person saves and sends (nothing is uploaded). With a model name it doubles as model data for the maintainer.</summary>
 async Task SaveSupportZip(string model){
  DiagnosticReport report=null;string safeLog="";var inv=result!=null?result.Inventory:null;
  bool ok=await Work("문제 신고용 정보 모으기",false,async t=>{
   string raw="";lock(logLock){try{using(var s=new FileStream(logPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){if(s.Length>2*1024*1024)s.Seek(-2*1024*1024,SeekOrigin.End);using(var r=new StreamReader(s,Encoding.UTF8))raw=r.ReadToEnd();}}catch{}}
   safeLog=Diagnostics.Redact(raw,Environment.UserName,Environment.MachineName,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
   report=await Task.Run(()=>SystemTools.CollectReport(model,inv));});
  if(!ok||report==null)return;
  using(var preview=new Form{Text=model!=null?"모델 장치 자료 확인 · "+model:"보낼 내용 확인",Width=Math.Min(900,Screen.FromControl(this).WorkingArea.Width),Height=Math.Min(640,Screen.FromControl(this).WorkingArea.Height),StartPosition=FormStartPosition.CenterParent,Font=Font}){
   var pages=new TabControl{Dock=DockStyle.Fill};var info=new TabPage("장치·시스템 정보");var logs=new TabPage("가림 처리한 작업 기록");
   info.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill,Text=Diagnostics.Json(report)});logs.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill,Text=safeLog});pages.TabPages.Add(info);pages.TabPages.Add(logs);
   var notice=new Label{Dock=DockStyle.Top,AutoSize=true,MaximumSize=new Size(860,0),Padding=new Padding(8),Text="하드웨어 ID·문제 코드·드라이버 버전과 가림 처리한 작업 기록을 ZIP으로 저장합니다. 자동으로 보내지 않아요. 내용을 확인한 뒤 저장해서 제작자에게 직접 전달하세요."};
   var footerBar=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};var save=new Button{Text="확인 후 ZIP 저장",DialogResult=DialogResult.OK,AutoSize=true,Padding=new Padding(8)};var close=new Button{Text="취소",DialogResult=DialogResult.Cancel,AutoSize=true,Padding=new Padding(8)};footerBar.Controls.Add(save);footerBar.Controls.Add(close);
   preview.Controls.Add(pages);preview.Controls.Add(footerBar);preview.Controls.Add(notice);preview.CancelButton=close;FitDpi(preview,this);if(preview.ShowDialog(this)!=DialogResult.OK)return;
  }
  using(var dialog=new SaveFileDialog{Filter="ZIP|*.zip",FileName=(model!=null?"SellingPoint-DeviceDB-"+model.Replace(" ","-"):"SellingPoint-문제신고-"+(UsbPacks.Label(report).Replace(" ","-")))+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip",DefaultExt="zip",AddExtension=true,OverwritePrompt=true}){
   if(dialog.ShowDialog(this)!=DialogResult.OK)return;string path=dialog.FileName;
   if(await Work("ZIP 저장",false,t=>Task.Run(()=>Diagnostics.Save(path,report,safeLog))))MessageBox.Show(this,"저장했어요:\n"+path,"저장 완료");
  }
 }
 /// <summary>Maintainer only (password): everything about this run without redaction — all devices with their full IDs, the plan with every
 /// candidate, this PC's display/Windows facts, the program's logs and the tail of Windows' own device-install log — saved as a ZIP on this PC.</summary>
 async Task SaveMaintainerZip(){
  string typed=null;
  using(var ask=new Form{Text="제작자 점검 자료",Width=420,Height=190,StartPosition=FormStartPosition.CenterParent,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}){
   var label=new Label{Text="제작자 비밀번호를 입력하세요.",Dock=DockStyle.Top,Height=44,Padding=new Padding(8)};
   var box=new TextBox{Dock=DockStyle.Top,UseSystemPasswordChar=true,MaxLength=64};
   var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=44,FlowDirection=FlowDirection.RightToLeft};var ok=new Button{Text="확인",DialogResult=DialogResult.OK,AutoSize=true};var cancel=new Button{Text="취소",DialogResult=DialogResult.Cancel,AutoSize=true};bar.Controls.Add(ok);bar.Controls.Add(cancel);
   ask.Controls.Add(box);ask.Controls.Add(label);ask.Controls.Add(bar);ask.AcceptButton=ok;ask.CancelButton=cancel;
   FitDpi(ask,this);if(ask.ShowDialog(this)!=DialogResult.OK)return;typed=box.Text;
  }
  if(!Diagnostics.MaintainerKey(typed)){MessageBox.Show(this,"비밀번호가 맞지 않아요.","제작자 점검 자료",MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
  string path;
  using(var dialog=new SaveFileDialog{Filter="ZIP|*.zip",FileName="SellingPoint-제작자점검-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip",DefaultExt="zip",AddExtension=true,OverwritePrompt=true}){if(dialog.ShowDialog(this)!=DialogResult.OK)return;path=dialog.FileName;}
  var inv=result!=null?result.Inventory:null;var items=result!=null?result.Items:new List<PlanItem>();
  // Facts that need the window are read here, on the UI thread.
  var facts=new StringBuilder();float dpi;using(var g=CreateGraphics())dpi=g.DpiX;
  facts.AppendLine("프로그램 버전: "+Diagnostics.AppVersionText).AppendLine("저장 시각: "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" ("+TimeZoneInfo.Local.Id+")");
  facts.AppendLine("PC: "+pcName).AppendLine("인식한 등록 모델: "+(detectedModel??"(없음)")).AppendLine("Windows: "+Environment.OSVersion.VersionString+(result!=null&&result.Os!=null?" / 검색 기준 "+result.Os:""));
  facts.AppendLine("화면: "+Screen.FromControl(this).Bounds.Width+"x"+Screen.FromControl(this).Bounds.Height+" · 글자 크기 "+(int)Math.Round(dpi/96f*100)+"% · 창 "+Width+"x"+Height).AppendLine("언어: "+System.Globalization.CultureInfo.CurrentUICulture.Name);
  facts.AppendLine("프로그램 폴더: "+app).AppendLine("DB 해시: "+PackageTrust.ManifestSha256);
  if(result!=null)facts.AppendLine("검색: 인터넷 "+(result.Online?"연결됨":"없음")+" · 카탈로그 실패 "+result.CatalogFailed+" · Windows Update 실패 "+result.OnlineFailed+" · DB "+result.DbSummary+(result.DbError!=null?" · DB 오류 "+result.DbError:"")+" · 드라이버 필요 "+result.Missing+" · 숨긴 장치 "+result.Ignored);
  else facts.AppendLine("검색: 아직 결과 없음");
  facts.AppendLine("화면 상태: "+statusBig.Text+" / "+statusSmall.Text).AppendLine("설치 옵션: 복원 지점 "+optRestore+" · 백업 "+optBackup+" · 새 버전 "+optNewer+" · 재부팅 대기 "+rebootPending);
  string logs=Path.GetDirectoryName(logPath);
  bool ok2=await Work("제작자 점검 자료 저장",false,t=>Task.Run(()=>{
   var devices=new StringBuilder();
   foreach(var d in inv??new List<Device>()){
    devices.AppendLine((TierSearch.NeedsDriver(d)?"[드라이버 필요] ":"")+(d.Name??"(이름 없음)")+" · 분류 "+d.Class+" · 문제 코드 "+d.Problem);
    devices.AppendLine("  인스턴스: "+d.Id).AppendLine("  드라이버: "+d.Provider+" "+d.Version+" ("+d.Inf+") · 순위 "+d.InstalledRank+" · 날짜 "+(d.InstalledDate==DateTime.MinValue?"-":d.InstalledDate.ToString("yyyy-MM-dd"))+" · 일치 ID "+d.MatchingId);
    devices.AppendLine("  하드웨어 ID: "+String.Join(" | ",d.HardwareIds??new string[0])).AppendLine("  호환 ID: "+String.Join(" | ",d.CompatibleIds??new string[0])).AppendLine();
   }
   var plan=new StringBuilder();
   foreach(var i in items){
    plan.AppendLine(i.Name+" · "+(i.Device!=null?i.Device.Id:""));
    plan.AppendLine("  선택: "+i.Source+" · "+i.Title+" · 체크 "+i.Selected+" · 자동 "+i.Auto+" · 상태 "+i.State+" · 안내 "+i.Hint+" · 메모 "+i.Note);
    foreach(var a in i.Alternatives)plan.AppendLine("  다른 후보: "+a.Source+" · "+a.Title+" · 메모 "+a.Note);
    plan.AppendLine();
   }
   var files=new List<string>();
   try{files.AddRange(new DirectoryInfo(logs).GetFiles("*.log").OrderByDescending(f=>f.LastWriteTimeUtc).Take(20).Select(f=>f.FullName));}catch{}
   files.Add(Path.Combine(logs,"auto-error.txt"));files.Add(Path.Combine(state,"online-candidates.json"));
   files.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"INF","setupapi.dev.log"));
   var texts=new List<KeyValuePair<string,string>>{new KeyValuePair<string,string>("summary.txt",facts.ToString()),new KeyValuePair<string,string>("devices.txt",devices.ToString()),new KeyValuePair<string,string>("plan.txt",plan.ToString())};
   Diagnostics.SaveMaintainer(path,texts,files,4L*1024*1024);
  }));
  if(ok2)MessageBox.Show(this,"저장했어요:\n"+path+"\n\n가림 처리를 하지 않은 자료예요. 다른 사람에게 주지 마세요.","저장 완료");
 }
 async Task ExportModelData(){
  string model;using(var dialog=new Form{Text="모델 장치 자료 추출 · 실제 모델 선택",Width=480,Height=200,StartPosition=FormStartPosition.CenterParent,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}){
   var label=new Label{Text="이 PC의 실제 미니PC 모델을 고르세요. 설치 없이 장치 정보만 저장합니다.",Dock=DockStyle.Top,Height=44,Padding=new Padding(8)};
   var select=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDown};select.Items.AddRange(MiniPcProfiles.ListModels(state));if(!String.IsNullOrEmpty(detectedModel))select.Text=detectedModel;
   var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=44,FlowDirection=FlowDirection.RightToLeft};var ok=new Button{Text="자료 추출",DialogResult=DialogResult.OK,AutoSize=true};var cancel=new Button{Text="취소",DialogResult=DialogResult.Cancel,AutoSize=true};bar.Controls.Add(ok);bar.Controls.Add(cancel);
   dialog.Controls.Add(select);dialog.Controls.Add(label);dialog.Controls.Add(bar);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
   FitDpi(dialog,this);if(dialog.ShowDialog(this)!=DialogResult.OK)return;model=(select.Text??"").Trim();
  }
  if(!MiniPcProfiles.ValidName(model)){MessageBox.Show(this,"모델 이름을 입력하세요 (파일 이름에 쓸 수 없는 문자 제외).","모델 이름");return;}
  await SaveSupportZip(model);
 }
 async Task ConfigureFeed(){
  using(var dialog=new OpenFileDialog{Filter="갱신 연결 설정 JSON|*.json"}){if(dialog.ShowDialog(this)!=DialogResult.OK)return;
   var bytes=PackageFeed.ReadFile(dialog.FileName,16384);var profile=PackageFeed.Read<FeedProfile>(bytes);profile.Validate();
   string fingerprint;using(var hash=System.Security.Cryptography.SHA256.Create())fingerprint=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(profile.PublicKey))).Replace("-","");
   if(MessageBox.Show(this,"DB 제공자: "+profile.Name+"\n주소: "+profile.Url+"\n공개키 SHA-256: "+fingerprint+"\n\n이 제공자가 서명한 드라이버 목록을 신뢰합니다. 알고 있는 제작자가 제공한 설정만 연결하세요. 검색할 때 이 주소에서 DB를 받으며 기기 정보는 보내지 않습니다.","DB 제공자 신뢰 확인",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
   PackageFeed.AtomicWrite(Path.Combine(state,"update-source.json"),PackageFeed.Write(profile));
  }
  await Search();
 }
}
}
