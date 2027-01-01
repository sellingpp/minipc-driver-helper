// First-run notice: what the program does, what it never collects, whose drivers they are. Shown once per notice version; declining
// closes the program without changing anything.
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SellingPoint {
public sealed partial class MainForm {
 const string NoticeVersion="3"; // 3: v0.26 — USB driver folders, device list saved on USB without internet, internet check (v0.30: same content, three-line summary first)
 string NoticeFile{get{return Path.Combine(state,"notice-accepted.txt");}}
 bool NoticeAccepted(){try{return File.Exists(NoticeFile)&&File.ReadAllText(NoticeFile).Trim()==NoticeVersion;}catch{return false;}}
 /// <summary>--accept-terms (deployment scripts): the administrator who starts the unattended run accepts the notice for this PC.</summary>
 void AcceptNoticeForUnattended(){try{Directory.CreateDirectory(state);File.WriteAllText(NoticeFile,NoticeVersion);Log("명령줄 --accept-terms: 실행한 관리자가 처음 실행 안내에 동의한 것으로 기록했습니다.");}catch(Exception ex){Log("안내 동의 저장 실패: "+ex.Message);}}
 public static readonly string[] NoticeLines={
  "한눈에 보기",
  "• 드라이버가 없는 장치를 찾아 Microsoft 공식 서버에서 받아 설치해요.",
  "• 개인정보를 수집하거나 어디로도 보내지 않아요.",
  "• 설치 전에 복원 지점을 만들어서, 문제가 생기면 되돌릴 수 있어요.",
  "",
  "──── 자세한 내용 ────",
  "",
  "이 프로그램이 하는 일",
  "• 이 PC에서 드라이버가 없거나 맞지 않는 장치를 찾아 설치합니다.",
  "• 드라이버는 Microsoft 공식 서버(Microsoft Update 카탈로그·Windows Update)에서 이 PC로 직접 받거나, 사용자가 USB에 준비한 것을 씁니다. 프로그램 안에는 드라이버 파일이 없습니다.",
  "• 받은 드라이버는 전자서명과 파일 해시를 확인한 뒤에만 설치하고, 설치 전에 복원 지점을 만듭니다.",
  "",
  "수집하지 않는 것",
  "• 어떤 정보도 서버로 보내지 않습니다. 통계·광고·계정이 없습니다. 인터넷 연결은 Microsoft 드라이버 서버뿐입니다.",
  "• 인터넷이 없을 때는 이 PC의 장치 목록(CPU 이름·장치 종류를 나타내는 ID·드라이버 버전)을 USB에 저장할 수 있습니다. 다른 PC에서 이 PC용 드라이버를 받는 데만 쓰입니다. 사용자 이름·파일·네트워크 정보는 들어가지 않습니다.",
  "• 작업 기록은 이 PC 안에만 남습니다 (더보기 → 작업 기록 보기).",
  "",
  "드라이버의 이용 조건",
  "• 드라이버는 Intel·AMD·Realtek·MediaTek 등 각 제조사의 것이며 제조사 이용 조건이 적용됩니다.",
  "• USB에 담은 드라이버는 본인 PC 복구용입니다. 다른 사람에게 나눠 주거나 인터넷에 올리지 마세요.",
  "",
  "책임",
  "• 드라이버 설치는 시스템을 바꾸는 작업입니다. 문제가 생기면 더보기 → Windows 도구 → 시스템 복원으로 되돌릴 수 있습니다.",
  "• 이 프로그램은 MIT 라이선스로 '있는 그대로' 제공되며, 사용으로 생긴 문제에 대해 제작자는 책임지지 않습니다. 동의하지 않으면 '닫기'를 누르세요. 아무것도 바뀌지 않습니다."};
 bool ShowFirstRunNotice(){
  if(NoticeAccepted())return true;
  using(var dialog=new Form{Text="셀링포인트 드라이버 도우미 · 처음 실행 안내",Width=Math.Min(720,Screen.PrimaryScreen.WorkingArea.Width),Height=Math.Min(560,Screen.PrimaryScreen.WorkingArea.Height),StartPosition=FormStartPosition.CenterScreen,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,BackColor=Color.White}){
   var text=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Color.White,BorderStyle=BorderStyle.None,Text=String.Join("\r\n",NoticeLines)};
   var pad=new Panel{Dock=DockStyle.Fill,Padding=new Padding(18,16,18,8),BackColor=Color.White};pad.Controls.Add(text);
   var footerBar=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12)};
   var close=new Button{Text="닫기 (동의 안 함)",DialogResult=DialogResult.Cancel,AutoSize=true,Padding=new Padding(10,6,10,6)};var ok=new Button{Text="확인했고 동의합니다",DialogResult=DialogResult.OK,AutoSize=true,Padding=new Padding(10,6,10,6)};Style(ok,true);
   footerBar.Controls.Add(close);footerBar.Controls.Add(ok);dialog.Controls.Add(pad);dialog.Controls.Add(footerBar);dialog.CancelButton=close;dialog.AcceptButton=null;
   dialog.Shown+=(s,e)=>{text.SelectionStart=0;text.SelectionLength=0;ok.Focus();};
   FitDpi(dialog,null);if(dialog.ShowDialog()!=DialogResult.OK)return false;
  }
  try{Directory.CreateDirectory(state);File.WriteAllText(NoticeFile,NoticeVersion);}catch(Exception ex){Log("안내 동의 저장 실패: "+ex.Message);}
  return true;
 }
}
}
