using System;
namespace SellingPoint { public static class PackageOutcome {
 public static string Evaluate(bool scanned,bool present,int problem,string actual,string target,bool requested,bool reboot,bool failed){
  Version a,t;bool same=Version.TryParse(actual,out a)&&Version.TryParse(target,out t)&&a==t;
  if(scanned&&present&&problem==0&&same)return "적용 확인";
  if(!scanned)return "장치 재확인 실패";
  if(!present)return "장치 확인 불가";
  if(!requested)return failed?"중단 · 설치 요청 전":"설치 요청 안 됨";
  if(reboot)return "재부팅 후 확인 필요";
  if(failed)return "오류 · 적용 미확인";
  if(problem!=0)return TierSearch.RestartFixes(problem)?"재부팅 후 확인 · "+TierSearch.ProblemText(problem):"장치 오류 · "+TierSearch.ProblemText(problem);
  return "적용 미확인 · 목표 버전과 다름";
 }
}}
