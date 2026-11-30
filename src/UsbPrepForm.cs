// "USB에 드라이버 담기" — choose which PC the drivers are for and where to save them; the main window then does the work.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SellingPoint {
public sealed class UsbJob {public string Kind;public string Model;public UsbRequest Request;public UsbDrive Drive;public bool CopyProgram=true;}
public sealed class UsbPrepForm:Form {
 readonly RadioButton request=new RadioButton(),model=new RadioButton(),thisPc=new RadioButton(),network=new RadioButton();
 readonly ComboBox requests=new ComboBox(),models=new ComboBox(),drives=new ComboBox();readonly Label estimate=new Label(),hint=new Label();
 readonly Button go=new Button();
 /// <summary>The person confirms the drivers are for their own PC before anything is downloaded (the drivers belong to their makers and must not be passed on).</summary>
 readonly CheckBox own=new CheckBox();
 readonly string app;readonly PackageCatalog db;readonly List<Device> inventory;readonly List<UsbRequest> requestList;
 public UsbJob Job;
 /// <summary>Size of the network pack, computed beforehand off the UI thread (the chip selection reads the whole DB); -1 = not known.</summary>
 public long NetworkBytes=-1;
 readonly Dictionary<string,long> estimates=new Dictionary<string,long>();
 public UsbPrepForm(string app,PackageCatalog db,List<UsbRequest> requestList,List<UsbDrive> driveList,List<Device> inventory,string detectedModel,UsbRequest preset,Font font,long networkBytes=-1,bool online=true){
  this.app=app;this.db=db;this.inventory=inventory;this.requestList=requestList??new List<UsbRequest>();NetworkBytes=networkBytes;
  Text="USB에 드라이버 담기";Font=font;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Color.White;
  Width=640;Height=630;
  var t=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,Padding=new Padding(20,16,20,12),AutoScroll=true,BackColor=Color.White};
  Action<Control> add=c=>{t.RowStyles.Add(new RowStyle(SizeType.AutoSize));t.Controls.Add(c);};
  add(new Label{Text=online?"인터넷이 안 되는 PC에서 쓸 드라이버를 지금 받아 USB에 저장해요. 이 PC에는 아무것도 설치하지 않아요.":"지금은 이 PC에 인터넷이 없어서 '이 PC 백업'만 할 수 있어요. 다른 PC용 드라이버는 인터넷이 되는 PC에서 이 프로그램으로 받으세요.",AutoSize=true,MaximumSize=new Size(580,0),Margin=new Padding(0,0,0,12),ForeColor=online?Color.Black:Color.FromArgb(146,64,14)});
  add(new Label{Text="어느 PC용인가요?",Font=new Font(font,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,0,0,6)});
  // request from a PC without internet
  request.Text="다른 PC가 USB에 남긴 장치 목록대로 받기";request.AutoSize=true;request.Enabled=this.requestList.Count>0&&online;
  requests.DropDownStyle=ComboBoxStyle.DropDownList;requests.Width=540;requests.Margin=new Padding(22,0,0,8);foreach(var r in this.requestList)requests.Items.Add(r.Label+" · "+r.Saved.ToString("M/d HH:mm")+" 저장 · 드라이버 필요 "+r.Needed+"개");
  if(requests.Items.Count>0){requests.SelectedIndex=preset!=null?Math.Max(0,this.requestList.FindIndex(x=>x.File==preset.File)):0;requests.Enabled=online;add(request);add(requests);} // no request on the USB: the choice is not shown at all
  // registered model
  model.Text="미니PC 모델을 골라서 받기 (그 모델의 드라이버 전체)";model.AutoSize=true;add(model);
  models.DropDownStyle=ComboBoxStyle.DropDownList;models.Width=300;models.Margin=new Padding(22,0,0,8);foreach(string m in UsbPacks.Models(app))models.Items.Add(m);
  if(models.Items.Count>0)models.SelectedIndex=Math.Max(0,models.Items.IndexOf(detectedModel??""));else model.Enabled=false;if(!online){model.Enabled=false;models.Enabled=false;}add(models);
  // this PC
  thisPc.Text="이 PC를 포맷하기 전에 백업해 두기 (지금 드라이버 + 최신 공식 드라이버)";thisPc.AutoSize=true;thisPc.Enabled=inventory!=null;add(thisPc);
  add(new Label{Text="포맷 후 같은 USB를 꽂고 프로그램을 실행하면 인터넷 없이 모두 설치돼요.",AutoSize=true,ForeColor=Color.FromArgb(100,110,125),Margin=new Padding(22,0,0,8),MaximumSize=new Size(560,0)});
  // network
  network.Text="아직 모르는 PC용 · 랜/와이파이 드라이버만";network.AutoSize=true;network.Enabled=online;add(network);
  int chips=UsbPacks.NetworkTargets(app).Count;
  add(new Label{Text="어떤 PC든 인터넷부터 연결할 수 있게 유선 랜·와이파이(Intel·Realtek·MediaTek·Qualcomm)·USB 랜/와이파이·아이폰 USB 테더링 드라이버를 담아요"+(chips>0?" (칩 "+chips+"종, Windows 10·11)":"")+". 인터넷만 되면 나머지는 프로그램이 받아요. 새 미니PC를 사기 전에 하나 만들어 두면 좋아요.",AutoSize=true,ForeColor=Color.FromArgb(100,110,125),Margin=new Padding(22,0,0,12),MaximumSize=new Size(560,0)});
  // drive
  add(new Label{Text="저장할 곳",Font=new Font(font,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,4,0,6)});
  drives.DropDownStyle=ComboBoxStyle.DropDownList;drives.Width=400;foreach(var d in driveList.Where(x=>!x.System))drives.Items.Add(d);foreach(var d in driveList.Where(x=>x.System))drives.Items.Add(d);
  var def=UsbPacks.DefaultDrive(app);if(drives.Items.Count>0){int idx=def==null?0:drives.Items.Cast<UsbDrive>().ToList().FindIndex(x=>x.Root==def.Root);drives.SelectedIndex=Math.Max(0,idx);}add(drives);
  estimate.AutoSize=true;estimate.Margin=new Padding(0,10,0,4);estimate.MaximumSize=new Size(580,0);add(estimate);
  hint.AutoSize=true;hint.ForeColor=Color.FromArgb(146,64,14);hint.MaximumSize=new Size(580,0);hint.Text="";add(hint);
  // One short line: a check box does not wrap its text. The reason goes on the label below.
  own.Text="받은 드라이버는 내 PC에만 쓰고, 다른 사람에게 주지 않을게요.";
  own.AutoSize=true;own.Margin=new Padding(0,8,0,0);own.ForeColor=Color.FromArgb(146,64,14);own.CheckedChanged+=(s,e)=>Refresh2();add(own);
  add(new Label{Text="드라이버의 저작권은 각 제조사에 있어서, 나눠 주거나 인터넷에 올리면 안 돼요. 체크해야 받을 수 있어요.",AutoSize=true,ForeColor=Color.FromArgb(100,110,125),Margin=new Padding(22,2,0,0),MaximumSize=new Size(556,0)});
  var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12),BackColor=Color.FromArgb(248,250,252)};
  go.Text="받기 시작";go.AutoSize=true;go.Padding=new Padding(16,6,16,6);go.FlatStyle=FlatStyle.Flat;go.BackColor=Color.FromArgb(22,163,74);go.ForeColor=Color.White;go.FlatAppearance.BorderSize=0;
  var cancel=new Button{Text="취소",DialogResult=DialogResult.Cancel,AutoSize=true,Padding=new Padding(12,6,12,6)};bar.Controls.Add(go);bar.Controls.Add(cancel);
  Controls.Add(t);Controls.Add(bar);CancelButton=cancel;MainForm.FitDpi(this,null);
  // A device list waiting on the USB is why the person is here; otherwise this PC's own model, else the general network pack. Offline: only the backup works.
  if(!online)thisPc.Checked=true;else if(request.Enabled)request.Checked=true;else if(model.Enabled&&!String.IsNullOrEmpty(detectedModel)&&models.Items.Contains(detectedModel))model.Checked=true;else network.Checked=true;
  foreach(var rb in new[]{request,model,thisPc,network})rb.CheckedChanged+=(s,e)=>Refresh2();
  requests.SelectedIndexChanged+=(s,e)=>{if(request.Enabled)request.Checked=true;Refresh2();};models.SelectedIndexChanged+=(s,e)=>{model.Checked=true;Refresh2();};drives.SelectedIndexChanged+=(s,e)=>Refresh2();
  go.Click+=(s,e)=>Accept();Refresh2();
 }
 string Kind{get{return request.Checked?"request":model.Checked?"model":thisPc.Checked?"thispc":"network";}}
 long Estimate(){
  string key=Kind+"|"+(Kind=="model"?(string)models.SelectedItem:Kind=="request"?(SelectedRequest()==null?"":SelectedRequest().File):"");
  long cached;if(estimates.TryGetValue(key,out cached))return cached;
  long bytes=EstimateNow();estimates[key]=bytes;return bytes;
 }
 long EstimateNow(){
  try{
   switch(Kind){
    case "model":return models.SelectedItem==null?0:UsbPacks.Estimate(UsbPacks.PackagesFor(db,UsbPacks.ModelDevices(app,(string)models.SelectedItem),new[]{UsbPacks.Win11,UsbPacks.Win10}));
    case "network":return NetworkBytes>=0?NetworkBytes:UsbPacks.Estimate(UsbPacks.NetworkPackages(app,db));
    case "thispc":return inventory==null?0:UsbPacks.Estimate(UsbPacks.PackagesFor(db,inventory.Where(d=>!TierSearch.Accessory(d)&&(TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d)||UsbPacks.ThirdParty(d))).ToList(),new[]{UsbPacks.Win11}));
    default:{var r=SelectedRequest();return r==null?0:UsbPacks.Estimate(UsbPacks.PackagesFor(db,CatalogLive.ReportDevices(r.Report).Where(d=>TierSearch.NeedsDriver(d)||TierSearch.PreferVendor(d)).ToList(),new[]{CatalogLive.ReportWindows(r.Report)}));}
   }
  }catch{return 0;}
 }
 UsbRequest SelectedRequest(){return requestList.Count==0||requests.SelectedIndex<0||requests.SelectedIndex>=requestList.Count?null:requestList[requests.SelectedIndex];}
 void Refresh2(){
  long bytes=Estimate();var drive=drives.SelectedItem as UsbDrive;string size=bytes>0?"약 "+UsbPacks.Size(bytes):"";
  string extra=Kind=="thispc"?" + 지금 드라이버 백업 (보통 0.3~1.5GB)":Kind=="request"?" + Microsoft 서버에서 더 받을 수 있음 (보통 1GB 이내)":"";
  estimate.Text=(size.Length>0?"받을 크기 "+size+extra:Kind=="request"?"그 PC에 필요한 드라이버를 Microsoft 서버에서 찾아 받아요":"받을 크기 확인 중")+(drive!=null?" · 저장할 곳 여유 "+UsbPacks.Size(drive.Free):"");
  go.Enabled=own.Checked&&drive!=null&&(Kind!="request"||SelectedRequest()!=null)&&(Kind!="model"||models.SelectedItem!=null);
  go.BackColor=go.Enabled?Color.FromArgb(22,163,74):Color.FromArgb(160,174,192); // grey until the box is ticked, so it is clear why it cannot be pressed yet
  hint.Text=drive!=null&&drive.System?"선택한 곳은 Windows 드라이브예요. 포맷하면 함께 지워지니 USB나 다른 드라이브를 고르세요.":"";
 }
 void Accept(){
  var drive=drives.SelectedItem as UsbDrive;if(drive==null)return;
  // What cannot be measured beforehand (this PC's driver backup, extra downloads for a device list) is allowed for, so a small stick does not fill up halfway.
  long bytes=Estimate()+(Kind=="thispc"?UsbPacks.BackupRoom:Kind=="request"?UsbPacks.CatalogRoom:0);
  if(drive.Free>0&&bytes>drive.Free-64L*1024*1024){MessageBox.Show(this,"저장할 곳의 여유 공간이 부족해요.\n필요: 약 "+UsbPacks.Size(bytes)+(Kind=="thispc"?" (드라이버 백업 포함)":Kind=="request"?" (추가로 받을 드라이버 포함)":"")+"\n여유: "+UsbPacks.Size(drive.Free)+"\n\n더 큰 USB를 쓰거나 USB의 파일을 정리한 뒤 다시 해 주세요.","공간 부족");return;}
  if(drive.System&&MessageBox.Show(this,"Windows 드라이브("+drive.Root+")에 저장하면 포맷할 때 함께 지워져요. 그래도 여기에 저장할까요?","저장 위치 확인",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  Job=new UsbJob{Kind=Kind,Model=(string)models.SelectedItem,Request=SelectedRequest(),Drive=drive};DialogResult=DialogResult.OK;Close();
 }
}
public sealed partial class MainForm {
 async Task UsbClicked(UsbRequest preset=null){
  if(busy)return;PackageCatalog db=null;List<UsbRequest> requests=null;List<UsbDrive> drives=null;long netBytes=-1;
  SetStatus("USB에 드라이버 담기","준비하고 있어요");
  if(!await Work("USB 준비",false,async t=>{await Task.Run(()=>{string s;db=PackageFeed.Load(app,state,false,t,Log,out s);requests=UsbPacks.FindRequests(DriverSources.DefaultRoots(app)).Where(q=>!OwnRequest(q.File)).ToList();drives=UsbPacks.Drives();try{netBytes=UsbPacks.Estimate(UsbPacks.NetworkPackages(app,db));}catch(Exception ex){Log("네트워크 모음 크기 계산 실패: "+ex.Message);}});})){if(result!=null)AfterSearch();return;}
  if(drives.Count==0){Inform("저장할 USB나 드라이브를 찾지 못했어요. USB를 꽂고 다시 눌러 주세요.","USB에 드라이버 담기");if(result!=null)AfterSearch();return;}
  // The internet is checked before the choices are shown: without it only the backup of this PC works, and the dialog says so up front.
  bool online=await Task.Run(()=>SearchEngine.OnlineCheck());
  if(!online&&result==null){Inform("이 기능은 인터넷이 되는 PC에서 써요. 인터넷에 연결한 뒤 다시 눌러 주세요.","USB에 드라이버 담기");return;}
  UsbJob job;
  using(var f=new UsbPrepForm(app,db,requests,drives,result!=null?result.Inventory:null,detectedModel,preset,Font,netBytes,online)){if(f.ShowDialog(this)!=DialogResult.OK){if(result!=null)AfterSearch();return;}job=f.Job;}
  if(!online&&job.Kind!="thispc"){Inform("이 PC가 인터넷에 연결되어 있지 않아요. 드라이버를 받으려면 인터넷 되는 PC에서 실행하세요.","USB에 드라이버 담기");if(result!=null)AfterSearch();return;}
  PackResult r=null;var inv=result!=null?result.Inventory:null;string label=job.Kind=="thispc"?(String.IsNullOrEmpty(detectedModel)?(pcName.Length>0?pcName:"이PC"):detectedModel)+"-포맷준비":null;Version os=result!=null?result.Os:null;
  SetStatus("USB에 드라이버를 담고 있어요","저장할 곳: "+job.Drive.Label);HideBanner();
  var localRoots=new List<string>{cache,TierSearch.BundledRoot(app)};localRoots.AddRange(TierSearch.ExtraPackRoots);
  // packs already on the target drive (an earlier, interrupted run): their files are copied instead of downloaded again
  try{localRoots.AddRange(DriverSources.DiscoverAll(new[]{job.Drive.Root},null).Where(s=>s.Kind==DriverSource.Kinds.OfflinePack).Select(s=>s.Path));}catch(Exception ex){Log("USB 기존 드라이버 확인 실패: "+ex.Message);}
  localRoots=localRoots.Where(x=>!String.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
  bool ok=await Work("USB에 드라이버 담기",true,async token=>{r=await Task.Run(()=>{
   PackResult x;
   switch(job.Kind){
    case "model":x=UsbPacks.BuildModel(app,db,job.Model,job.Drive.Root,localRoots,token,SetPhase);break;
    case "network":x=UsbPacks.BuildNetwork(app,db,job.Drive.Root,localRoots,token,SetPhase);break;
    case "thispc":x=UsbPacks.BuildThisPc(db,inv??Platform.Scan(),label,job.Drive.Root,localRoots,os??Platform.OsVersion(),token,Log,SetPhase);break;
    default:x=UsbPacks.BuildRequest(db,job.Request,job.Drive.Root,cache,localRoots,token,Log,SetPhase);break;
   }
   if(job.CopyProgram)try{x.ProgramCopy=UsbPacks.CopyProgram(app,job.Drive.Root,Log);}catch(Exception ex){Log("프로그램 복사 실패: "+ex.Message);}
   return x;});});
  if(!ok||r==null){if(result!=null)AfterSearch();return;}
  var text=new System.Text.StringBuilder();text.AppendLine("USB에 담았어요.");text.AppendLine();text.AppendLine("위치: "+r.Folder);
  text.AppendLine("드라이버 "+(r.Packages+r.Folders)+"개"+(r.Bytes>0?" · "+UsbPacks.Size(r.Bytes):""));
  if(r.Missing.Count>0){text.AppendLine();text.AppendLine("Microsoft 서버에 없어 담지 못한 장치 "+r.Missing.Count+"개:");foreach(string m in r.Missing.Take(6))text.AppendLine("  · "+m);text.AppendLine("  (제조사 홈페이지 드라이버를 그 폴더의 Drivers 폴더에 풀어 넣으면 함께 찾아요)");}
  if(r.Failed.Count>0){text.AppendLine();text.AppendLine("받기 실패 "+r.Failed.Count+"개:");foreach(string m in r.Failed.Take(4))text.AppendLine("  · "+m);
   text.AppendLine(job.Kind=="request"?"  요청은 USB에 남겨 두었어요. 인터넷을 확인하고 다시 '그 PC용 드라이버 받기'를 누르면 다시 시도해요 (이미 받은 것은 다시 받지 않아요).":"  인터넷을 확인하고 같은 항목으로 다시 받으면 못 받은 것만 다시 받아요.");}
  text.AppendLine();text.Append(job.Kind=="thispc"?"포맷 후 이 USB를 꽂고 프로그램을 실행하세요. 인터넷 없이 설치돼요.":"이 USB를 그 PC에 꽂고 프로그램을 실행하세요"+(r.ProgramCopy!=null?" (USB의 "+UsbPacks.ProgramFolder+" 폴더에 프로그램도 넣어 두었어요)":"")+". 인터넷 없이 설치돼요.");
  Log(text.ToString().Replace("\r\n"," / "));SetStatus("USB에 드라이버를 담았어요",r.Folder);
  Inform(text.ToString(),"USB에 드라이버 담기");
  if(result!=null)AfterSearch();
 }
}
}
