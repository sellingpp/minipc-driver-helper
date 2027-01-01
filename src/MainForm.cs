// Main window (v0.26): one screen, one big button.
//   header        program name, this PC (maker/model, registered model when recognised), Windows version
//   status card   what was found, in one sentence; progress while working
//   banner        only when something needs the person: no internet (how to get online / USB), connect Wi-Fi, restart, USB request
//   actions       [드라이버 N개 설치]  [USB에 드라이버 담기]  [더보기 ▾]
//   list          one row per device that needs attention (driver, where it comes from, live status); devices that are fine are not listed
// Everything else (options, Windows tools, maintainer tools) is in the 더보기 menu.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SellingPoint {
public sealed partial class MainForm:Form {
 // ---------- colours ----------
 static readonly Color Back=Color.FromArgb(244,246,250),Card=Color.White,Ink=Color.FromArgb(17,24,39),Muted=Color.FromArgb(100,110,125),Line=Color.FromArgb(226,231,239);
 static readonly Color Green=Color.FromArgb(22,163,74),GreenDark=Color.FromArgb(21,128,61),Red=Color.FromArgb(185,28,28);
 static readonly Color InfoBack=Color.FromArgb(232,241,255),InfoInk=Color.FromArgb(30,64,175),WarnBack=Color.FromArgb(255,247,230),WarnInk=Color.FromArgb(146,64,14),OkBack=Color.FromArgb(236,253,243),OkInk=Color.FromArgb(22,101,52);

 // ---------- state ----------
 readonly string state,logPath,cache,app;
 SearchResult result;List<PlanItem> rows=new List<PlanItem>();
 bool busy;volatile bool cancellable;int ops;CancellationTokenSource cts;readonly object logLock=new object();
 readonly List<string> extraFolders=new List<string>();
 bool optRestore=true,optBackup=true,optNewer=false;DateTime lastBackupUtc=DateTime.MinValue;
 /// <summary>Devices the person unchecked: later rounds of the same run keep them unchecked.</summary>
 readonly HashSet<string> userOff=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 string savedRequest;bool requestTried;string detectedModel;string pcName="";bool pcModelKnown;string typedName="";bool rebootPending;
 internal AutoOptions StartAuto;public int AutoExitCode;

 // ---------- controls ----------
 readonly TableLayoutPanel layout=new TableLayoutPanel();
 readonly Label title=new Label(),pcLine=new Label(),version=new Label(),statusBig=new Label(),statusSmall=new Label(),footer=new Label(),bannerText=new Label();
 readonly Panel card=new Panel(),banner=new Panel();readonly FlowLayoutPanel bannerButtons=new FlowLayoutPanel(),actionsBar=new FlowLayoutPanel();
 readonly ProgressBar progress=new ProgressBar();readonly DataGridView grid=new DataGridView();
 readonly Button installButton=new Button(),usbButton=new Button(),moreButton=new Button(),stopButton=new Button();
 readonly System.Windows.Forms.Timer netTimer=new System.Windows.Forms.Timer();bool netChecking;

 public MainForm(){
  app=AppDomain.CurrentDomain.BaseDirectory;
  state=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SellingPointDriverHelper");
  string logs=Path.Combine(state,"Logs");Directory.CreateDirectory(logs);logPath=Path.Combine(logs,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".log");
  cache=Path.Combine(state,"Packages");CatalogLive.Cache=cache;
  {string packages=cache,backups=Path.Combine(state,"Backups");Task.Run(()=>{CatalogLive.PruneCache(packages,14,3L*1024*1024*1024,Log);InstallSafety.PruneBackups(backups,5,Log);});}
  BuildLayout();
  FormClosing+=(s,e)=>{if(busy&&!cancellable){e.Cancel=true;MessageBox.Show(this,"설치가 끝날 때까지 기다려 주세요. 설치 도중에 닫으면 장치가 불안정해질 수 있어요.","잠시만요");}else if(busy&&cts!=null)cts.Cancel();};
  Shown+=(s,e)=>Fire(Startup);
 }

 // =====================================================================================================================
 // layout
 // =====================================================================================================================
 void BuildLayout(){
  Font=new Font("Malgun Gothic",9.75f);Text="셀링포인트 드라이버 도우미";
  Width=940;Height=760;MinimumSize=new Size(720,520);StartPosition=FormStartPosition.CenterScreen;BackColor=Back;
  layout.Dock=DockStyle.Fill;layout.ColumnCount=1;layout.RowCount=6;layout.Padding=new Padding(20,16,20,12);layout.BackColor=Back;
  for(int i=0;i<4;i++)layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
  Controls.Add(layout);
  // header
  var head=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,Margin=new Padding(0,0,0,10)};head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
  title.Text="셀링포인트 드라이버 도우미";title.Font=new Font("Malgun Gothic",17f,FontStyle.Bold);title.ForeColor=Ink;title.AutoSize=true;title.Margin=new Padding(0);
  version.Text="v"+Diagnostics.AppVersionText;version.ForeColor=Muted;version.AutoSize=true;version.Anchor=AnchorStyles.Right|AnchorStyles.Top;version.Margin=new Padding(0,8,0,0);
  pcLine.Text="이 PC를 확인하고 있어요";pcLine.ForeColor=Muted;pcLine.AutoSize=true;pcLine.Margin=new Padding(1,2,0,0);
  head.Controls.Add(title,0,0);head.Controls.Add(version,1,0);head.Controls.Add(pcLine,0,1);head.SetColumnSpan(pcLine,2);layout.Controls.Add(head,0,0);
  // status card
  card.Dock=DockStyle.Top;card.BackColor=Card;card.Padding=new Padding(18,14,18,14);card.Margin=new Padding(0,0,0,10);card.AutoSize=true;card.AutoSizeMode=AutoSizeMode.GrowAndShrink;
  var inner=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=3,BackColor=Card};
  statusBig.Font=new Font("Malgun Gothic",14f,FontStyle.Bold);statusBig.ForeColor=Ink;statusBig.AutoSize=true;statusBig.Text="준비하고 있어요";statusBig.Margin=new Padding(0,0,0,4);
  statusSmall.ForeColor=Muted;statusSmall.AutoSize=true;statusSmall.Text="안내를 확인하면 시작해요";statusSmall.Margin=new Padding(0,0,0,6);
  progress.Style=ProgressBarStyle.Marquee;progress.MarqueeAnimationSpeed=30;progress.Height=6;progress.Dock=DockStyle.Top;progress.Margin=new Padding(0,4,0,0);
  inner.Controls.Add(statusBig,0,0);inner.Controls.Add(statusSmall,0,1);inner.Controls.Add(progress,0,2);card.Controls.Add(inner);layout.Controls.Add(card,0,1);
  card.Paint+=(s,e)=>{using(var p=new Pen(Line))e.Graphics.DrawRectangle(p,0,0,card.Width-1,card.Height-1);};
  // banner
  banner.Dock=DockStyle.Top;banner.AutoSize=true;banner.AutoSizeMode=AutoSizeMode.GrowAndShrink;banner.Padding=new Padding(16,12,16,10);banner.Margin=new Padding(0,0,0,10);banner.Visible=false;
  var binner=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=2,BackColor=Color.Transparent};
  bannerText.AutoSize=true;bannerText.Margin=new Padding(0,0,0,6);bannerButtons.AutoSize=true;bannerButtons.WrapContents=true;bannerButtons.Margin=new Padding(0);bannerButtons.Dock=DockStyle.Top;
  binner.Controls.Add(bannerText,0,0);binner.Controls.Add(bannerButtons,0,1);banner.Controls.Add(binner);layout.Controls.Add(banner,0,2);
  layout.SizeChanged+=(s,e)=>FitText();FitText();
  // actions
  actionsBar.Dock=DockStyle.Top;actionsBar.AutoSize=true;actionsBar.WrapContents=true;actionsBar.Margin=new Padding(0,0,0,10);
  Style(installButton,true);installButton.Text="준비 중";installButton.Enabled=false;installButton.Font=new Font("Malgun Gothic",11.5f,FontStyle.Bold);installButton.Padding=new Padding(22,9,22,9);
  installButton.Click+=(s,e)=>Fire(InstallClicked);
  Style(usbButton,false);usbButton.Text="USB에 드라이버 담기";usbButton.Click+=(s,e)=>Fire(()=>UsbClicked());
  Style(moreButton,false);moreButton.Text="더보기 ▾";moreButton.Click+=(s,e)=>ShowMoreMenu();
  Style(stopButton,false);stopButton.Text="중지";stopButton.Visible=false;stopButton.Click+=(s,e)=>{if(cts!=null&&cancellable){cts.Cancel();stopButton.Enabled=false;SetPhase("중지하는 중");}};
  new ToolTip().SetToolTip(usbButton,"인터넷이 안 되는 PC에서 쓸 드라이버를 이 PC에서 미리 받아 USB에 저장합니다.");
  actionsBar.Controls.Add(installButton);actionsBar.Controls.Add(usbButton);actionsBar.Controls.Add(moreButton);actionsBar.Controls.Add(stopButton);layout.Controls.Add(actionsBar,0,3);
  // list
  BuildGrid();layout.Controls.Add(grid,0,4);
  footer.AutoSize=true;footer.ForeColor=Muted;footer.Margin=new Padding(0,8,0,0);footer.Text="";layout.Controls.Add(footer,0,5);
  foreach(var l in new[]{title,pcLine,version,statusBig,statusSmall,footer,bannerText})l.UseMnemonic=false;
  netTimer.Interval=5000;netTimer.Tick+=(s,e)=>{if(Idle&&!netChecking)CheckNet();};
  AcceptButton=installButton; // Enter starts the install (it asks first)
  KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.F5&&Idle){e.Handled=true;Fire(()=>Search());}};
  FitDpi(this,null);
 }
 /// <summary>Scales a finished window to the display's text size (125–175%). Called last, when the size and every control are in place.
 /// The order of the two lines matters on Windows (checked on a 175% display): the dimensions first, then the mode. The other way round
 /// (mode, then dimensions) nothing is scaled and the window stays at its 100% size. The window is then kept inside the screen.</summary>
 internal static void FitDpi(Form f,Control near){
  TightButtons(f);f.AutoScaleDimensions=new SizeF(96,96);f.AutoScaleMode=AutoScaleMode.Dpi;
  Rectangle area=(near!=null?Screen.FromControl(near):Screen.PrimaryScreen).WorkingArea;
  Size min=f.MinimumSize;if(min.Width>area.Width||min.Height>area.Height)f.MinimumSize=new Size(Math.Min(min.Width,area.Width),Math.Min(min.Height,area.Height));
  if(f.Width>area.Width)f.Width=area.Width;if(f.Height>area.Height)f.Height=area.Height;
 }
 /// <summary>Long texts wrap at the window width.
 /// The 56 is the cards' inner space at 100%; it grows with the text size like the cards' padding (36 at 100%) does.</summary>
 void FitText(){int w=Math.Max(300,(layout.ClientSize.Width>0?layout.ClientSize.Width:Width)-layout.Padding.Horizontal-Math.Max(56,card.Padding.Horizontal*56/36));statusSmall.MaximumSize=new Size(w,0);bannerText.MaximumSize=new Size(w-8,0);pcLine.MaximumSize=new Size(w,0);footer.MaximumSize=new Size(w,0);}
 /// <summary>Auto-sized buttons follow their text (already larger at 125–175%) and their scaled padding. Without this the scaling multiplies
 /// the whole button a second time and the buttons come out far too wide and tall.</summary>
 static void TightButtons(Control c){var b=c as Button;if(b!=null&&b.AutoSize)b.AutoSizeMode=AutoSizeMode.GrowAndShrink;foreach(Control k in c.Controls)TightButtons(k);}
 static void Style(Button b,bool primary){
  b.AutoSize=true;b.FlatStyle=FlatStyle.Flat;b.Padding=new Padding(14,7,14,7);b.Margin=new Padding(0,0,8,0);b.Cursor=Cursors.Hand;
  if(primary){b.BackColor=Green;b.ForeColor=Color.White;b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=GreenDark;}
  else{b.BackColor=Color.White;b.ForeColor=Ink;b.FlatAppearance.BorderColor=Color.FromArgb(203,211,224);b.FlatAppearance.MouseOverBackColor=Color.FromArgb(241,245,249);}
  b.EnabledChanged+=(s,e)=>{if(primary)b.BackColor=b.Enabled?Green:Color.FromArgb(160,174,192);};
 }
 void BuildGrid(){
  grid.Dock=DockStyle.Fill;grid.BackgroundColor=Card;grid.BorderStyle=BorderStyle.None;grid.RowHeadersVisible=false;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;
  grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=false;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.GridColor=Line;grid.EnableHeadersVisualStyles=false;
  grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(248,250,252);grid.ColumnHeadersDefaultCellStyle.ForeColor=Muted;grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Color.FromArgb(248,250,252);
  grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(4,6,4,6);grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
  grid.DefaultCellStyle.Padding=new Padding(4,0,4,0);grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(232,241,255);grid.DefaultCellStyle.SelectionForeColor=Ink;grid.DefaultCellStyle.ForeColor=Ink;
  // Fixed pixel sizes are scaled by hand (display scaling 125–150% is common on mini PCs with a TV); long texts wrap and the row grows instead of being cut.
  float scale;using(var g=CreateGraphics())scale=g.DpiX/96f;grid.RowTemplate.Height=(int)(34*scale);grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.DisplayedCells;grid.StandardTab=true;
  grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.ShowCellToolTips=true;grid.ScrollBars=ScrollBars.Vertical; // columns always fit the width
  var check=new DataGridViewCheckBoxColumn{Name="설치",HeaderText="설치",AutoSizeMode=DataGridViewAutoSizeColumnMode.None,Width=(int)(48*scale),ReadOnly=false};grid.Columns.Add(check);
  foreach(var c in new[]{new[]{"장치","32"},new[]{"설치할 드라이버","30"},new[]{"받는 곳","12"},new[]{"상태","30"}}){int i=grid.Columns.Add(c[0],c[0]);grid.Columns[i].FillWeight=Int32.Parse(c[1]);grid.Columns[i].ReadOnly=true;grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;}
  grid.Columns[3].MinimumWidth=(int)(90*scale);grid.Columns[1].MinimumWidth=(int)(150*scale);grid.Columns[4].MinimumWidth=(int)(170*scale);
  grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
  grid.CellValueChanged+=(s,e)=>{if(rendering||e.RowIndex<0||e.ColumnIndex!=0)return;var item=grid.Rows[e.RowIndex].Tag as PlanItem;if(item==null)return;item.Selected=Convert.ToBoolean(grid.Rows[e.RowIndex].Cells[0].Value);if(item.Selected)userOff.Remove(item.Device.Id);else userOff.Add(item.Device.Id);grid.Rows[e.RowIndex].Cells[4].Value=StatusText(item);PaintRow(grid.Rows[e.RowIndex],item);UpdateSummary();};
  grid.CellMouseDown+=(s,e)=>{if(e.Button==MouseButtons.Right&&e.RowIndex>=0){grid.ClearSelection();grid.Rows[e.RowIndex].Selected=true;var item=grid.Rows[e.RowIndex].Tag as PlanItem;if(item!=null)ShowRowMenu(item);}};
 }
 bool rendering;

 // =====================================================================================================================
 // logging / status
 // =====================================================================================================================
 void Log(string line){
  if(line==null)return;string text=DateTime.Now.ToString("HH:mm:ss")+"  "+line+Environment.NewLine;
  lock(logLock){try{File.AppendAllText(logPath,text,Encoding.UTF8);}catch{}}
 }
 void Ui(Action a){if(IsDisposed)return;if(InvokeRequired){try{BeginInvoke(a);}catch(ObjectDisposedException){}catch(InvalidOperationException){}}else a();}
 void SetPhase(string text){Ui(()=>{statusSmall.Text=text;});Log("· "+text);}
 void SetStatus(string big,string small){Ui(()=>{statusBig.Text=big;statusSmall.Text=small??"";});}
 void ShowBanner(Color back,Color ink,string text,params Button[] buttons){
  Ui(()=>{FitText();banner.BackColor=back;bannerText.ForeColor=ink;bannerText.Text=text;bannerButtons.Controls.Clear();foreach(var b in buttons){b.Enabled=Idle;bannerButtons.Controls.Add(b);}bannerButtons.Visible=buttons.Length>0;banner.Visible=true;});
 }
 void HideBanner(){Ui(()=>{banner.Visible=false;});}
 /// <summary>Yes/No question (Ask) and plain message (Inform) of the main flow. Replaceable for the UI demo on the build host.</summary>
 internal static Func<IWin32Window,string,string,bool,bool> AskHook=(owner,text,caption,yesDefault)=>MessageBox.Show(owner,text,caption,MessageBoxButtons.YesNo,yesDefault?MessageBoxIcon.Question:MessageBoxIcon.Warning,yesDefault?MessageBoxDefaultButton.Button1:MessageBoxDefaultButton.Button2)==DialogResult.Yes;
 internal static Action<IWin32Window,string,string> InformHook=(owner,text,caption)=>MessageBox.Show(owner,text,caption,MessageBoxButtons.OK,MessageBoxIcon.Information);
 bool Ask(string text,string caption,bool yesDefault){return AskHook(this,text,caption,yesDefault);}
 void Inform(string text,string caption){InformHook(this,text,caption);}
 /// <summary>Start an async action from a click; errors are logged (Work shows them).</summary>
 async void Fire(Func<Task> f){ops++;RefreshControls();try{await f();}catch(Exception ex){Log(ex.ToString());SetStatus("문제가 생겼어요","더보기 → 작업 기록 보기에서 내용을 확인할 수 있어요. ("+ex.Message+")");}finally{ops--;RefreshControls();}}
 /// <summary>No operation running (an operation can span several busy periods, e.g. search → install → search).</summary>
 bool Idle{get{return ops==0&&!busy;}}
 void RefreshControls(){
  if(IsDisposed)return;bool idle=Idle;
  usbButton.Enabled=idle;moreButton.Enabled=idle;grid.ReadOnly=!idle;foreach(DataGridViewColumn col in grid.Columns)col.ReadOnly=!idle||col.Index!=0;
  foreach(Control b in bannerButtons.Controls)b.Enabled=idle; // e.g. "지금 재부팅" must not be clickable while installing
  installButton.Enabled=idle&&SelectedCount>0;if(idle)UpdateSummary();
 }
 Button BannerButton(string text,Action click,bool primary=false){var b=new Button{Text=text};Style(b,primary);b.Padding=new Padding(10,4,10,4);b.Click+=(s,e)=>click();return b;}

 /// <summary>The last busy period ended because the person pressed 중지 (not because something failed).</summary>
 bool lastWorkCancelled;
 /// <summary>Busy period. Returns false when cancelled or failed (the error is logged and, unless quiet, shown).</summary>
 async Task<bool> Work(string what,bool canCancel,Func<CancellationToken,Task> fn,bool quiet=false){
  if(busy)return false;busy=true;cancellable=canCancel;cts=new CancellationTokenSource();netTimer.Stop();lastWorkCancelled=false;
  RefreshControls();stopButton.Visible=canCancel;stopButton.Enabled=canCancel;progress.Visible=true;Log("== "+what);
  try{await fn(cts.Token);return true;}
  catch(OperationCanceledException){lastWorkCancelled=true;Log("중지됨: "+what);SetStatus("중지했어요","");return false;}
  catch(Exception ex){Log(ex.ToString());SetStatus("문제가 생겼어요",Friendly(ex));if(!quiet&&StartAuto==null)Inform(Friendly(ex),what);return false;}
  finally{busy=false;cancellable=false;var c=cts;cts=null;try{c.Dispose();}catch{}progress.Visible=false;stopButton.Visible=false;RefreshControls();ArmNetTimer();}
 }
 static string Friendly(Exception ex){
  for(var e=ex;e!=null;e=e.InnerException){if(!(e is IOException))continue;int code=e.HResult&0xFFFF;if(code==20||code==21||code==55||code==1167)return "프로그램이 있는 USB/외장 드라이브 연결이 끊겼어요. 다시 꽂은 뒤 [다시 검색]을 눌러 주세요. 프로그램 폴더를 바탕화면에 복사해 실행하면 더 안전해요.";}
  return ex.Message;
 }

 // =====================================================================================================================
 // start-up
 // =====================================================================================================================
 async Task Startup(){
  var area=Screen.FromControl(this).WorkingArea;Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
  if(StartAuto!=null&&StartAuto.AcceptTerms&&!NoticeAccepted())AcceptNoticeForUnattended();
  if(!ShowFirstRunNotice()){if(StartAuto!=null)AutoExitCode=AutoOptions.ExitCode(0,0,false,true);Close();return;}
  await Task.Run(()=>{try{var mm=SystemTools.MakerModel();pcName=(mm.Key+" "+mm.Value).Trim();pcModelKnown=mm.Value.Length>0;}catch{}});
  if(StartAuto!=null){await RunCommandLineAuto(StartAuto);return;}
  await Search();
 }

 // =====================================================================================================================
 // search
 // =====================================================================================================================
 SearchOptions Options(){return new SearchOptions{App=app,State=state,Cache=cache,IncludeNewer=optNewer,ExtraFolders=new List<string>(extraFolders)};}
 async Task<bool> Search(bool quiet=false){
  HideBanner();SetStatus("드라이버를 찾고 있어요","장치 확인을 시작합니다");installButton.Text="드라이버 찾는 중";
  SearchResult found=null;
  bool ok=await Work("드라이버 검색",true,async token=>{found=await Task.Run(()=>SearchEngine.Run(Options(),token,Log,SetPhase));},quiet);
  if(!ok||found==null){
   if(result!=null)Render();
   // Stopped or failed: the way on is one visible button, not a menu entry or F5.
   if(!quiet)ShowBanner(lastWorkCancelled?InfoBack:WarnBack,lastWorkCancelled?InfoInk:WarnInk,lastWorkCancelled?"검색을 멈췄어요. 준비되면 다시 검색을 눌러 주세요.":"검색을 끝내지 못했어요. 잠시 후 다시 검색을 눌러 주세요. 계속 안 되면 더보기 → '문제 신고용 정보 저장'으로 제작자에게 알려 주세요.",BannerButton("다시 검색",()=>Fire(()=>Search()),true));
   return false;
  }
  result=found;rows=found.Items;foreach(var i in rows)if(userOff.Contains(i.Device.Id))i.Selected=false;
  if(detectedModel==null)detectedModel=UsbPacks.DetectModel(app,found.Inventory,pcModelKnown,SystemTools.ProcessorName())??"";
  Render();AfterSearch();ArmNetTimer();if(installButton.Enabled)installButton.Focus();return true;
 }
 void Render(){
  rendering=true;
  try{
   grid.Rows.Clear();
   foreach(var item in rows){
    int i=grid.Rows.Add(item.Selected,item.Name,DriverText(item),item.Source==PlanSource.None?"—":item.Origin,StatusText(item));var row=grid.Rows[i];row.Tag=item;
    row.Cells[0].ReadOnly=item.Source==PlanSource.None;row.Cells[2].ToolTipText=item.Source==PlanSource.None?"":item.Title+"\n"+item.Provider+" · "+item.Version+(item.Bytes>0?" · "+UsbPacks.Size(item.Bytes):"")+(item.Alternatives.Count>0?"\n다른 후보 "+item.Alternatives.Count+"개 (오른쪽 클릭)":"");
    row.Cells[4].ToolTipText=item.Note??"";PaintRow(row,item);
   }
  }finally{rendering=false;}
  UpdateSummary();
 }
 static string DriverText(PlanItem i){
  if(i.Source==PlanSource.None)return "—";
  string t=i.Title??"";t=System.Text.RegularExpressions.Regex.Replace(t,@"\s*\((?:\d+\.){2,}\d+\)\s*$","").Trim();if(t.Length>60)t=t.Substring(0,57)+"…";
  return t+(String.IsNullOrEmpty(i.Version)?"":" "+i.Version)+(i.Alternatives.Count>0?"  (+"+i.Alternatives.Count+")":"");
 }
 static string Need(Device d){string g=TierSearch.GenericLabel(d);if(g!=null)return g.Split('·')[0].Trim();if(TierSearch.NeedsDriver(d))return d.Problem==28?"드라이버 없음":TierSearch.ProblemText(d.Problem);if(TierSearch.Reinstallable(d))return TierSearch.ProblemText(d.Problem);return "더 잘 맞는 드라이버";}
 string StatusText(PlanItem i){
  if(!String.IsNullOrEmpty(i.State))return Display(i.State);
  if(i.Source==PlanSource.None)return (result==null||result.Online?"찾지 못함 · ":"")+ShortNote(i.Note);
  if(i.Selected)return "설치 예정 · "+Need(i);
  if(!String.IsNullOrEmpty(i.Hint))return i.Hint;
  return (i.Auto?"선택 안 함 · ":"직접 확인 후 선택 · ")+Need(i);
 }
 /// <summary>Why the row is there; a newer version of the installed driver says so with the version it replaces.</summary>
 string Need(PlanItem i){
  if(i.Source==PlanSource.Package&&i.Package!=null&&i.Package.MatchStatus==MatchKind.Same&&i.Package.AgeStatus==AgeKind.Newer)return "새 버전 · 지금 "+(String.IsNullOrEmpty(i.Device.Version)?"버전 모름":i.Device.Version);
  return Need(i.Device);
 }
 /// <summary>Engine result texts in the words people use ("설치"), for the list and the summary. The engine texts themselves stay as they are (reports, exit codes).</summary>
 internal static string Display(string state){
  string s=state??"";
  if(s=="적용 확인")return "설치 완료";
  if(s=="재부팅 후 확인 필요")return "재부팅하면 완료";
  if(s.StartsWith("재부팅 후 확인 · "))return "재부팅하면 완료 · "+s.Substring("재부팅 후 확인 · ".Length);
  if(s=="적용 미확인 · 목표 버전과 다름")return "설치했지만 확인 안 됨 · 버전이 다름";
  if(s=="오류 · 적용 미확인")return "오류 · 설치 확인 안 됨";
  if(s=="설치 요청됨 · 확인 중")return "설치 확인 중";
  if(s.StartsWith("설치 요청 완료"))return "설치 요청함 · 다시 검색하면 확인돼요";
  return s;
 }
 /// <summary>The list shows the short form; the full reason is the cell's tooltip.</summary>
 static string ShortNote(string note){note=note??"";if(note.Contains("공식 사이트에서 설치"))return note.Substring(note.IndexOf(" · ")+3).Replace(" (안내 띠의 버튼)","");if(note.Contains("오른쪽 클릭"))return "오른쪽 클릭 → 칩 제조사 페이지";if(note.Contains("Drivers"))return "제조사 드라이버를 USB 'Drivers' 폴더에";if(note.Contains("인터넷 연결 후"))return "인터넷 연결 후 찾아요";if(note.Contains("USB에 이 장치"))return "USB에 없음 · 인터넷 필요";if(note.Contains("Windows Update 검색 실패"))return "잠시 후 다시 검색";return note;}
 void PaintRow(DataGridViewRow row,PlanItem i){
  Color c=Ink;string s=i.State??"";
  bool offline=result!=null&&!result.Online;
  if(i.Source==PlanSource.None)c=offline?Muted:Red; // without internet nothing was searched yet: not an error
  else if(String.IsNullOrEmpty(s)&&!i.Selected&&!String.IsNullOrEmpty(i.Hint))c=WarnInk;
  else if(s.StartsWith("적용 확인")||s.StartsWith("설치 완료"))c=OkInk;else if(s.StartsWith("설치 안 함")||s.StartsWith("오류")||s.StartsWith("중단"))c=WarnInk;else if(s.StartsWith("재부팅"))c=InfoInk;
  row.Cells[4].Style.ForeColor=c;row.Cells[4].Style.SelectionForeColor=c;
  row.DefaultCellStyle.BackColor=i.Source==PlanSource.None&&!offline?Color.FromArgb(255,250,250):Card;
 }
 void UpdateItem(PlanItem item,string text){
  Ui(()=>{item.State=text;foreach(DataGridViewRow r in grid.Rows)if(r.Tag==item){r.Cells[4].Value=StatusText(item);r.Cells[4].ToolTipText=text??"";PaintRow(r,item);break;}});
 }
 int SelectedCount{get{return SelectedRows.Count();}}
 IEnumerable<PlanItem> SelectedRows{get{return rows.Where(i=>i.Selected&&i.Source!=PlanSource.None&&String.IsNullOrEmpty(i.State));}}
 void UpdateSummary(){
  if(IsDisposed)return;
  string os=result!=null&&result.Os!=null?SystemTools.WindowsName(result.Os):"Windows";
  pcLine.Text=(!String.IsNullOrEmpty(detectedModel)?detectedModel:pcName.Length>0?pcName:"이 PC")+" · "+os;
  if(!Idle)return;
  int n=SelectedCount;installButton.Text=n>0?"드라이버 "+n+"개 설치":rows.Any(i=>i.Source!=PlanSource.None&&String.IsNullOrEmpty(i.State))?"설치할 항목을 체크하세요":result==null?"검색이 끝나지 않았어요":"설치할 드라이버 없음";installButton.Enabled=n>0&&Idle;
  if(result==null)return;
  int ok=result.Inventory.Count-result.Missing-result.Inventory.Count(d=>d.Problem!=0&&!TierSearch.NeedsDriver(d));
  footer.Text="정상 장치 "+Math.Max(0,ok)+"개는 목록에 표시하지 않아요"+(result.Ignored>0?" · 숨긴 장치 "+result.Ignored+"개":"")+" · 장치를 오른쪽 클릭하면 다른 드라이버를 고를 수 있어요 · F5: 다시 검색";
 }
 /// <summary>Status card and banner after a search.</summary>
 void AfterSearch(){
  var r=result;int install=SelectedCount,unresolved=r.Unresolved.Count,manual=r.Installable.Count(i=>!i.Selected);
  string usb=r.Sources.Count>0?" · USB 드라이버 "+r.Sources.Count+"곳":"";
  string trouble=(r.DbError!=null?" · 드라이버 DB를 읽지 못해 다른 방법으로 찾았어요":"")+(r.CatalogFailed&&r.Secure==null?" · Microsoft 카탈로그 연결이 불안정해요(잠시 후 다시 검색)":"");
  if(!r.Online){
   // Nothing was looked up online yet, so nothing "failed": say what happens once the PC is online.
   if(install>0)SetStatus("설치할 드라이버 "+install+"개를 찾았어요","USB에서 "+install+"개 찾음"+(unresolved>0?" · 나머지 "+unresolved+"개는 인터넷 연결 후 찾아요":"")+trouble);
   else if(r.Missing==0&&unresolved==0)SetStatus("모든 드라이버가 설치되어 있어요","인터넷 없이 확인했어요"+usb+trouble);
   else if(unresolved>0)SetStatus("인터넷에 연결하면 드라이버 "+unresolved+"개를 찾아 드려요","지금은 인터넷이 없어요"+usb+trouble);
   else SetStatus("드라이버가 필요한 장치 "+r.Missing+"개","목록에서 설치할 항목을 체크하세요 · 지금은 인터넷이 없어요"+usb+trouble);
  }
  else if(install>0)SetStatus("설치할 드라이버 "+install+"개를 찾았어요",TierSearch.GroupSummary(SelectedRows.Select(i=>i.Group))+(r.Missing==0?" (모두 새 버전)":"")+(unresolved>0?" · 못 찾은 장치 "+unresolved+"개":"")+(manual>0?" · 직접 선택할 수 있는 후보 "+manual+"개":"")+usb+trouble);
  else if(r.Missing==0&&unresolved==0)SetStatus("모든 드라이버가 설치되어 있어요","설치가 필요한 장치가 없어요"+usb+trouble);
  else SetStatus("드라이버가 필요한 장치 "+Math.Max(r.Missing,unresolved)+"개",(unresolved>0?"자동으로 설치할 드라이버를 찾지 못했어요. 안내를 확인해 주세요":"목록에서 설치할 항목을 체크하세요")+usb+trouble);
  if(rebootPending){ShowRebootBanner();return;}
  if(!r.Online){
   bool netMissing=r.MissingNetwork>0&&!r.LocalNetworkCandidate;
   if(r.Missing==0&&unresolved==0&&install==0)ShowBanner(InfoBack,InfoInk,"인터넷에 연결하면 더 잘 맞는 드라이버가 있는지 한 번 더 찾아요. 지금 상태로도 문제는 없어요.");
   else if(install>0&&!netMissing)ShowBanner(InfoBack,InfoInk,"인터넷 없이 USB에 담아 온 드라이버로 설치해요. 랜·와이파이가 잡히면 나머지는 인터넷으로 이어서 찾아요.");
   else OfflineHelp(install>0);
   return;
  }
  if(r.Secure!=null){
   // Online, but HTTPS to Microsoft fails (usually the PC's date after a format): say so instead of listing every driver as "not found".
   var fix=new List<Button>();if(r.Secure.Clock)fix.Add(BannerButton("날짜·시간 설정 열기",()=>SystemTools.Open("ms-settings:dateandtime"),true));
   fix.Add(BannerButton("다시 검색",()=>Fire(()=>Search()),!r.Secure.Clock));
   ShowBanner(WarnBack,WarnInk,r.Secure.Text,fix.ToArray());return;
  }
  var requests=UsbPacks.FindRequests(DriverSources.DefaultRoots(app)).Where(q=>!OwnRequest(q.File)).ToList();
  if(requests.Count>0){var q=requests[0];ShowBanner(InfoBack,InfoInk,"이 USB에 다른 PC("+q.Label+")의 장치 목록이 있어요 ("+q.Saved.ToString("M/d HH:mm")+" 저장, 드라이버가 필요한 장치 "+q.Needed+"개). 그 PC에 필요한 드라이버를 받아 USB에 담을까요?",BannerButton("그 PC용 드라이버 받기",()=>Fire(()=>UsbClicked(q)),install==0));return;}
  var makers=r.OnlineFailed?new List<VendorTool>():InstallSafety.VendorTools(r.Unresolved.Select(i=>i.Device));
  bool amdTool=makers.Any(v=>v.Vendor=="AMD");string appTip=InstallSafety.AmdSoftwareTip(InstallSafety.AmdGraphics(r.Inventory),Platform.AmdSoftwareInstalled(),amdTool,InstallSafety.AmdGraphicsDriverDate(r.Inventory));
  if(makers.Count>0){
   // e.g. AMD graphics of an older Ryzen mini PC: Microsoft only has PC-maker-locked uploads, AMD's own tool installs it.
   int others=unresolved-makers.Sum(v=>v.Devices);
   string text=(install>0?"먼저 [드라이버 "+install+"개 설치]를 하세요. ":"")+"Microsoft 서버에 드라이버가 없는 장치가 있어요. "+String.Join(" ",makers.Select(v=>v.Sentence))+(amdTool&&appTip!=null?" "+appTip:"")+(others>0?" 그 밖의 장치 "+others+"개는 목록에서 오른쪽 클릭 → 'Microsoft 카탈로그에서 찾아보기'나 PC 제조사 홈페이지를 확인하세요.":"");
   ShowBanner(install>0?InfoBack:WarnBack,install>0?InfoInk:WarnInk,text,makers.Take(2).Select(v=>BannerButton(v.Button,()=>SystemTools.Open(v.Page),install==0)).ToArray());
  }
  else if(unresolved>0&&install==0)ShowBanner(WarnBack,WarnInk,"못 찾은 장치는 목록에서 오른쪽 클릭 → 'Microsoft 카탈로그에서 찾아보기'로 확인하거나, PC 제조사 홈페이지에서 받은 드라이버를 더보기 → '드라이버 폴더 추가'로 넣어 주세요.",BannerButton("다시 검색",()=>Fire(()=>Search())));
  else if(install==0&&unresolved==0&&appTip!=null)ShowBanner(InfoBack,InfoInk,"드라이버는 모두 설치되어 있어요. "+appTip,BannerButton(InstallSafety.AmdButton,()=>SystemTools.Open(InstallSafety.AmdPage)));
  else HideBanner();
 }
 /// <summary>
 /// No internet: what is wrong in one sentence, then only the ways that work on this PC (Wi-Fi or LAN port that already works, Android USB
 /// tethering, another PC with this USB). The device list is saved on the USB stick once, for a PC with internet.
 /// </summary>
 void OfflineHelp(bool partial){
  if(!requestTried&&result!=null&&result.Missing>0){requestTried=true;try{var drive=UsbPacks.RequestDrive(app);if(drive!=null){var report=SystemTools.CollectReport(String.IsNullOrEmpty(detectedModel)?null:detectedModel,result.Inventory);savedRequest=UsbPacks.SaveRequest(report,drive.Root,OwnRequest);RememberOwnRequest(savedRequest);Log("장치 목록을 USB에 저장: "+savedRequest);}}catch(Exception ex){Log("장치 목록 저장 실패: "+ex.Message);}}
  var inv=result!=null?result.Inventory:new List<Device>();
  bool netDriverMissing=result!=null&&result.MissingNetwork>0&&!result.LocalNetworkCandidate,wifi=TierSearch.WorkingWifiAdapter(inv),wired=TierSearch.WorkingWiredAdapter(inv);
  Func<string,bool> missingKind=cc=>inv.Any(d=>TierSearch.NeedsDriver(d)&&TierSearch.IsNetworkDevice(d)&&(d.HardwareIds??new string[0]).Any(h=>h.IndexOf(cc,StringComparison.OrdinalIgnoreCase)>=0));
  bool noWifiDriver=missingKind("&CC_0280"),noLanDriver=missingKind("&CC_0200");
  string missing=noWifiDriver&&noLanDriver?"랜·와이파이":noWifiDriver?"와이파이":noLanDriver?"랜":"네트워크",working=wifi&&wired?"와이파이와 랜은":wifi?"와이파이는":"랜은";
  var text=new StringBuilder();
  if(netDriverMissing&&(wifi||wired))text.Append("인터넷이 연결되어 있지 않아요. "+missing+" 드라이버는 아직 없지만 이 PC의 "+working+" 동작 중이니 연결만 하면 돼요.");
  else if(netDriverMissing)text.Append("인터넷이 연결되어 있지 않고, 이 PC의 "+missing+" 드라이버도 아직 없어요.");
  else if(wifi||wired)text.Append("인터넷이 연결되어 있지 않아요. 이 PC의 "+working+" 동작 중이니 연결만 하면 돼요.");
  else text.Append("인터넷이 연결되어 있지 않아요.");
  text.Append(partial?" 지금 있는 드라이버를 먼저 설치하고, 나머지는 인터넷이 되면 이어서 찾을게요.":" 아래 방법 중 하나로 연결하면 드라이버를 자동으로 찾아요.");
  var ways=new List<string>();
  if(wifi)ways.Add("와이파이: 아래 '와이파이 연결'을 눌러 공유기를 고르세요.");
  if(wired)ways.Add("유선 랜: 공유기에 연결된 랜선을 이 PC에 꽂으세요.");
  ways.Add("안드로이드 휴대폰: 데이터가 되는 USB 케이블로 연결 → 휴대폰 설정 → 연결 → 모바일 핫스팟 및 테더링 → 'USB 테더링' 켜기 (드라이버 필요 없음)\n     · 메뉴가 다르면 설정에서 '테더링' 검색 · 켤 수 없으면 케이블을 바꿔 보세요 · 휴대폰이 와이파이에 붙어 있으면 데이터를 쓰지 않아요\n     · 아이폰은 Apple 드라이버가 필요해요: 더보기 → 도움말의 '휴대폰 USB 테더링 자세히'");
  ways.Add("다른 PC에서 받기: "+(savedRequest!=null?"이 PC의 장치 목록을 USB("+Path.GetPathRoot(savedRequest).TrimEnd('\\')+")에 저장했어요. 인터넷 되는 PC에서 이 USB의 프로그램을 실행해 드라이버를 담아 오세요.":"USB를 꽂고 아래 '이 PC 장치 목록 저장' → 인터넷 되는 PC에서 그 USB의 프로그램을 실행해 드라이버를 담아 오세요."));
  string[] marks={"①","②","③","④"};text.Append("\n");for(int i=0;i<ways.Count;i++)text.Append("\n"+marks[i]+" "+ways[i]);
  text.Append("\n\n인터넷이 연결되면 자동으로 다시 찾아요.");
  var buttons=new List<Button>();
  if(wifi)buttons.Add(BannerButton("와이파이 연결",Connectivity.OpenWifiList,true));
  buttons.Add(BannerButton("연결했어요 · 다시 검색",()=>Fire(()=>Search()),!wifi));
  if(savedRequest==null)buttons.Add(BannerButton("이 PC 장치 목록 저장",()=>Fire(()=>SaveDeviceList())));
  else if(NoModelName&&typedName.Length==0)buttons.Add(BannerButton("저장한 목록에 PC 이름 적기",()=>Fire(()=>SaveDeviceList())));
  ShowBanner(WarnBack,WarnInk,text.ToString(),buttons.ToArray());
 }
 void ArmNetTimer(){if(result!=null&&!result.Online&&StartAuto==null)netTimer.Start();else netTimer.Stop();}
 /// <summary>Internet check every few seconds while offline. Runs beside the window (nothing is disabled); a search starts only when online.</summary>
 async void CheckNet(){
  if(netChecking||busy||result==null||result.Online)return;netChecking=true;bool on=false;
  try{on=await Task.Run(()=>SearchEngine.OnlineCheck());}catch(Exception ex){Log("인터넷 확인 실패: "+ex.Message);}
  finally{netChecking=false;}
  if(on&&Idle&&result!=null&&!result.Online)Fire(OnlineAgain);
 }
 async Task OnlineAgain(){
  netTimer.Stop();Log("인터넷 연결이 확인되어 다시 찾습니다.");
  if(!await Search(true)){
   // stopped or failed (e.g. the USB stick with the program was pulled for tethering): no automatic retry loop, the person decides
   netTimer.Stop();ShowBanner(WarnBack,WarnInk,lastWorkCancelled?"인터넷 연결 후 검색을 멈췄어요. 준비되면 다시 검색을 눌러 주세요.":"인터넷은 연결됐지만 검색을 끝내지 못했어요. 프로그램이 있는 USB가 꽂혀 있는지 확인하고 다시 검색을 눌러 주세요.",BannerButton("다시 검색",()=>Fire(()=>Search()),true));
   return;
  }
  if(result!=null&&result.Online&&SelectedCount>0)ShowBanner(OkBack,OkInk,"인터넷이 연결되어 설치할 드라이버 "+SelectedCount+"개를 더 찾았어요.",BannerButton("이어서 설치",()=>Fire(()=>InstallClicked()),true));
 }
 /// <summary>Device lists this PC saved itself (SHA-256 of the file): not offered back to it as "another PC's request".</summary>
 string OwnRequestsFile{get{return Path.Combine(state,"own-requests.txt");}}
 void RememberOwnRequest(string file){try{Directory.CreateDirectory(state);File.AppendAllText(OwnRequestsFile,DriverCatalog.Fingerprint(file)+Environment.NewLine);}catch(Exception ex){Log("요청 기록 실패: "+ex.Message);}}
 bool OwnRequest(string file){
  try{if(savedRequest!=null&&String.Equals(Path.GetFullPath(file),Path.GetFullPath(savedRequest),StringComparison.OrdinalIgnoreCase))return true;
   if(!File.Exists(OwnRequestsFile))return false;string hash=DriverCatalog.Fingerprint(file);return File.ReadAllLines(OwnRequestsFile).Any(l=>l.Trim()==hash);}
  catch{return false;}
 }
 /// <summary>The firmware has no model name and the PC is not a registered model: a saved list would only be called "PC".</summary>
 bool NoModelName{get{return String.IsNullOrEmpty(detectedModel)&&!pcModelKnown;}}
 /// <summary>Ask for this PC's name (goes into the file name and the saved data). With <paramref name="maintainer"/> the name is required and the
 /// maintainer's password is asked in the same window. Null = cancelled, "" = left empty (only when not required).</summary>
 string AskPcName(string title,string note,bool maintainer){
  string start=typedName.Length>0?typedName:!String.IsNullOrEmpty(detectedModel)?detectedModel:pcModelKnown?pcName:"";
  start=new string(start.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
  using(var ask=new Form{Text=title,Width=460,Height=maintainer?270:226,StartPosition=FormStartPosition.CenterParent,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}){
   var label=new Label{Text=note,Dock=DockStyle.Top,Height=maintainer?60:84,Padding=new Padding(8)};var name=new TextBox{Name="pcName",Dock=DockStyle.Top,MaxLength=80,Text=start,TabIndex=0};
   var keyLabel=new Label{Text="제작자 비밀번호",Dock=DockStyle.Top,Height=40,Padding=new Padding(8,12,8,4)};var key=new TextBox{Name="key",Dock=DockStyle.Top,UseSystemPasswordChar=true,MaxLength=64,TabIndex=1};
   var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=44,FlowDirection=FlowDirection.RightToLeft,TabIndex=2};var ok=new Button{Text="확인",AutoSize=true};var cancel=new Button{Text="취소",DialogResult=DialogResult.Cancel,AutoSize=true};bar.Controls.Add(ok);bar.Controls.Add(cancel);
   ok.Click+=(s,e)=>{
    string typed=name.Text.Trim();
    if(maintainer&&typed.Length==0){MessageBox.Show(ask,"미니PC 이름을 적어 주세요.",title,MessageBoxButtons.OK,MessageBoxIcon.Information);name.Focus();return;}
    if(typed.Length>0&&!MiniPcProfiles.ValidName(typed)){MessageBox.Show(ask,"이 이름은 쓸 수 없어요. \\ / : * ? \" < > | 는 빼고 적어 주세요.",title,MessageBoxButtons.OK,MessageBoxIcon.Information);name.Focus();return;}
    if(maintainer&&!Diagnostics.MaintainerKey(key.Text)){MessageBox.Show(ask,"비밀번호가 맞지 않아요.",title,MessageBoxButtons.OK,MessageBoxIcon.Information);key.SelectAll();key.Focus();return;}
    ask.DialogResult=DialogResult.OK;
   };
   if(maintainer){ask.Controls.Add(key);ask.Controls.Add(keyLabel);}ask.Controls.Add(name);ask.Controls.Add(label);ask.Controls.Add(bar);ask.AcceptButton=ok;ask.CancelButton=cancel;
   ask.Shown+=(s,e)=>{if(maintainer&&name.TextLength>0)key.Focus();else name.Focus();};
   FitDpi(ask,this);if(ask.ShowDialog(this)!=DialogResult.OK)return null;typedName=name.Text.Trim();return typedName;
  }
 }
 async Task SaveDeviceList(){
  var drive=UsbPacks.RequestDrive(app);
  if(drive==null){var other=UsbPacks.DefaultDrive(app);
   if(other==null||!Ask("USB 메모리를 찾지 못했어요.\n대신 "+other.Root+" 드라이브에 저장할까요? (외장 SSD·외장 하드라면 '예')","장치 목록 저장",false)){Inform("USB를 꽂은 뒤 다시 눌러 주세요. 이 PC의 장치 목록을 담아 갈 USB가 필요해요.","장치 목록 저장");return;}
   drive=other;}
  string cpu=NoModelName?Diagnostics.ShortProcessor(SystemTools.ProcessorName()):"";
  if(NoModelName&&AskPcName("장치 목록 저장","이 PC의 이름을 읽지 못했어요"+(cpu.Length>0?" (CPU "+cpu+")":"")+". 나중에 알아볼 수 있게 제조사와 모델 이름을 적어 주세요. (비워 두면 CPU 이름으로 저장해요)",false)==null)return;
  string path=null,earlier=savedRequest;var inv=result!=null?result.Inventory:null;
  await Work("장치 목록 저장",false,async token=>{path=await Task.Run(()=>{var report=SystemTools.CollectReport(String.IsNullOrEmpty(detectedModel)?null:detectedModel,inv);if(NoModelName&&typedName.Length>0)report.Model=typedName;return UsbPacks.SaveRequest(report,drive.Root,OwnRequest);});});
  if(path==null)return;
  // The nameless list this run saved by itself a moment ago is the same list: keep only the one with the name.
  if(earlier!=null&&!String.Equals(earlier,path,StringComparison.OrdinalIgnoreCase))try{File.Delete(earlier);Log("이름을 적은 목록으로 바꿈: "+earlier);}catch(Exception ex){Log("먼저 저장한 목록 정리 실패: "+ex.Message);}
  savedRequest=path;requestTried=true;RememberOwnRequest(path);
  Inform("저장했어요: "+path+"\n\n인터넷 되는 PC에 이 USB를 꽂고 이 프로그램을 실행하면, 이 PC에 필요한 드라이버를 받아 USB에 담아 줘요.\n저장한 것은 CPU 이름, 장치 종류와 드라이버 정보뿐이에요(사용자 이름·파일·네트워크 정보 없음).","장치 목록 저장");
  if(result!=null&&!result.Online)OfflineHelp(SelectedCount>0);
 }
}
}
