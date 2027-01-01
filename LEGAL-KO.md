# 공개 배포(유튜브 구독자) 기준 법적·기술 검토 — v0.36 (2027-01-02 갱신, 최초 v0.17 2026-10-06)

변호사의 자문이 아닙니다. 공개된 약관을 직접 읽고 정리한 것이며, 구독자 배포 전에 한 번은 법률 확인을 권합니다. 2절의 인용은 2026-10-06에 확인한 원문입니다.

## 0. 한 줄 결론

**프로그램은 공개 배포해도 되지만, 드라이버 파일(바이너리)은 프로그램에 넣어 공개 배포하면 안 됩니다.** v0.29도 그 전제를 지킵니다. "포맷 후 인터넷이 안 되는" 문제는 재배포 없이 풉니다: 휴대폰 USB 테더링, 사용자가 인터넷 되는 PC에서 Microsoft 서버로부터 직접 받아 USB에 담는 드라이버 모음(인터넷 연결용·모델별·장치 목록 요청·포맷 전 준비), 본인 PC 백업, 이전 Windows(Windows.old)의 본인 드라이버.

**제작자가 지켜야 할 것 한 가지:** 구독자용으로 올리는 것은 프로그램 ZIP(소스+DB, 드라이버 없음)뿐입니다. 제작자가 미리 만든 'USB 드라이버 모음' 폴더를 다운로드로 올리거나 나눠 주면 아래 표의 E(공개 재배포)가 됩니다. 구독자 각자가 프로그램으로 만들게 안내하세요.

## 1. 배포 형태별 판단

| 형태 | 판단 | 근거 |
|---|---|---|
| **A. 프로그램만 배포.** 드라이버는 사용자 PC가 Microsoft 서버(Windows Update / Update Catalog 다운로드 서버)에서 직접 받음 | **가능.** v0.17 기본 동작 | 재배포가 아님. Windows Update Agent API는 공개 문서화된 Windows API. 각 드라이버의 EULA는 설치 시 Windows가 표시·적용 |
| **B. 사용자가 본인 PC 드라이버를 USB에 백업했다가 포맷 후 되돌림** (`포맷 전 드라이버 백업`) | **가능.** 사용자 본인의 복제·복원 | 프로그램은 `pnputil /export-driver`를 대신 실행할 뿐이며 어떤 파일도 배포하지 않음. Intel 단일 사용자 약관도 "copy the Software onto your organization's computers for your organization's use"를 허용 |
| **C. 사용자가 다른 PC에서 Microsoft 서버로부터 직접 받아 USB 랜팩을 만듦** (`오프라인 랜팩 준비`) | **가능 (사용자 본인 사용 범위).** | 프로그램 제작자는 배포 주체가 아님. 단, 사용자가 그 USB를 남에게 나눠주는 것은 사용자의 책임 — 프로그램의 README·화면에 명시 |
| **D. 제작자(셀링포인트)가 판매한 PC에 복구용 랜팩을 동봉** | **조건부 가능.** OEM 번들에 가까움 | Intel 배포용 EULA: OEM/IHV/ISV가 "distribute the Software to Your end-users, but only under a license agreement with terms at least as restrictive as those contained in Intel's Final, Single User License Agreement". AMD·Realtek·MediaTek은 별도 확인 필요 |
| **E. 제작자가 드라이버 묶음을 넣어 유튜브 구독자 등 불특정 다수에게 공개 배포** (3DP Net / SDIO 팩 방식) | **하지 말 것.** | AMD EULA §3: 사용자는 "distribute, publish, display, sublicense, assign or otherwise transfer the Software" 불가. Intel 단일 사용자 약관: "You may not copy, modify, rent, sell, distribute or transfer any part of the Software except as provided in this Agreement". Realtek·MediaTek: Windows 드라이버 재배포 허가 문구 확인 불가. 한국 저작권법상 컴퓨터프로그램의 무단 복제·배포는 저작재산권 침해(형사 처벌 대상)이며, 3DP·SDIO가 오래 운영된다는 사실은 허가의 증거가 아님 |

따라서 v0.17 ZIP에는 드라이버 파일이 없고, `offline-pack\`은 비어 있습니다. `tools\MAKE-DISTRIBUTION.cmd`가 만드는 "동봉본"은 **D 용도(판매 PC 동봉)** 로만 쓰고, 유튜브에 올리는 ZIP은 반드시 `offline-pack\`이 빈 상태여야 합니다. 스크립트는 두 가지를 구분해 만들도록 `-Public` 스위치를 두었습니다.

## 2. 확인한 약관 원문

- **Intel 배포용 EULA (OEM/IHV/ISV Distribution & Single User)** — "distribute the Software to Your end-users, but only under a license agreement with terms at least as restrictive as those contained in Intel's Final, Single User License Agreement" / "You will not otherwise assign, sublicense, lease, or in any other way transfer or disclose Software to any third party." — [원문 PDF](https://www.intel.com/content/dam/support/us/en/documents/server-products/intel-eula-(distribution-only).pdf)
- **Intel 단일 사용자·사이트 라이선스** — "You may copy the Software onto your organization's computers for your organization's use" / "You may not copy, modify, rent, sell, distribute or transfer any part of the Software except as provided in this Agreement" / "You may transfer the Software only if the recipient agrees to be fully bound by these terms and if you retain no copies" — [사본](https://cs.uwaterloo.ca/~brecht/servers/docs/PowerEdge-2600/en/IntelNIC/sla.htm)
- **AMD Software EULA §3 Restrictions** — 사용자는 "distribute, publish, display, sublicense, assign or otherwise transfer the Software or Documentation" 할 수 없음 — [AMD](https://www.amd.com/en/resources/support-articles/amd-software-eula.html)
- **Microsoft Update Catalog FAQ** — "a service from Microsoft that provides a listing of updates that can be distributed over a corporate network" / "Software updates you receive through the Microsoft Update Catalog are governed by any license terms that come with them." — [FAQ](https://catalog.update.microsoft.com/faq.aspx). Catalog 약관(Terms of Use) 본문은 이번 세션에서 열지 못했습니다. 공개 배포 전에 FAQ에 링크된 Terms of Use를 직접 한 번 읽어 두세요. 참고로 프로그램의 2단계(패키지 DB)는 Catalog 웹페이지를 사용자 PC에서 긁지 않고, 제작자가 미리 수집한 다운로드 URL(download.windowsupdate.com)로 파일만 받습니다. 3단계(Windows Update)는 Windows 자체 API입니다.
- **Realtek / MediaTek** — Realtek 다운로드 페이지에는 수락이 필요한 약관이 없고, 재배포 허가 문구도 없습니다. Linux용 Realtek 펌웨어 라이선스는 바이너리 재배포를 허용하지만 Windows 드라이버에 적용된다는 근거는 없습니다. — [Realtek 다운로드](https://www.realtek.com/Download/ToDownload?type=direct&downloadid=3806), [Realtek Firmware License(NetBSD 사본)](https://mirrors.mit.edu/NetBSD/NetBSD-release-9/src/external/realtek/urtwn/dist/Realtek-Firmware-License.txt)
- 3DP·SDIO 조사: 제작자 연구 노트 4절 (제작자용 ZIP에만 있음).

## 3. 공개 배포에 필요한 프로그램 쪽 요건 (v0.17 반영 상태)

| 항목 | 상태 |
|---|---|
| 드라이버 바이너리 미포함, 공식 서버 직접 다운로드, SHA-256·카탈로그 서명 검증 | 반영 |
| 처음 실행 안내(하는 일 / 수집하지 않는 것 / 제3자 약관 / 면책)와 동의 저장, 거부 시 아무것도 변경하지 않고 종료 | 반영 (`RecoveryUI.cs`) |
| 개인정보: 서버 전송 없음, 로그는 로컬, 진단 ZIP은 사용자가 직접 저장·전달. 개인정보처리방침 별도 게시 불필요(수집 자체가 없음)하지만 유튜브 설명란에 "정보 수집 없음" 한 줄 권장 | 반영 |
| 소스 공개(MIT) — 드라이버 EULA의 "오픈소스와 결합 금지" 조항(Intel)은 드라이버를 포함하지 않으므로 해당 없음 | 반영 |
| **코드 서명(Authenticode)** — 미서명 EXE는 SmartScreen/Smart App Control에 걸려 구독자 상당수가 실행 못 함. 개인 OV 인증서(SSL.com 등) 필요, 절차는 `CODE-SIGNING-KO.txt` | **미반영 (인증서 필요)** |
| 관리자 권한 요구 이유 명시(드라이버 설치는 관리자 필요) | README 반영 |
| 재배포 금지 안내: USB 랜팩/백업 폴더의 README에 "본인 PC 복구용, 타인 배포 금지" 명시 | 반영 |
| 상표: 3DP, SDIO, Intel, AMD, Realtek 등 이름은 설명 목적으로만 사용, 로고 미사용 | 반영 |
| SDIO(GPL) 분석은 동작 이해 목적. 코드·점수표·목록은 복사하지 않고 Microsoft 공개 문서 기준으로 새로 작성 → 프로그램 라이선스(MIT)에 영향 없음 (제작자 연구 노트 8절 (제작자용 ZIP에만 있음)) | 반영 (v0.21) |
| SDIO 저작권 전수 점검: SDIO 프로그램은 GPL v3+(문제 없음), SDIO 드라이버팩은 제조사 드라이버 모음이라 재배포 허락 확인 불가 → 팩 동봉·다운로드·읽기 기능 미구현, SDIO 실행파일 미동봉, 이름·로고·테마 미사용 (제작자 연구 노트 9절 (제작자용 ZIP에만 있음)) | 반영 (v0.22) |
| v0.23 REA 재분석의 Evidence(SDIO 의사코드 포함)는 공개 배포 ZIP에 넣지 않음. 문서에는 함수 주소·Evidence ID·동작 설명만 기록 | 반영 (v0.23) |
| v0.24 Microsoft Update Catalog 실시간 검색: 사용자 PC가 자기 장치용 드라이버를 Microsoft 서버에서 직접 받음(재배포 아님). 카탈로그 FAQ는 '회사 네트워크에 배포할 수 있는 업데이트 목록 서비스'이며 이용약관과 각 업데이트의 라이선스가 적용된다고 안내. 자동 접근에 대한 별도 규정은 확인하지 못함 → 요청 간격 0.35초 이상, 프로그램 이름을 밝힌 User-Agent, 허용된 Microsoft 다운로드 주소만, 다른 PC용 팩은 '본인 PC용·배포 금지' 안내 | 반영 (v0.24) · 상시 확인 필요 |
| v0.25 Microsoft 웹사이트 이용약관 재확인(microsoft.com/legal/terms-of-use): 로봇·크롤러를 직접 금지하는 조항은 없고, 서버에 과부하를 주는 이용과 '의도적으로 제공되지 않은 방법'으로 자료를 얻는 것을 금지. 소프트웨어는 함께 제공되는 사용권(EULA)을 따름. 서비스는 '개인적·비상업적 이용'이 기본 → 프로그램은 공개 페이지만 일반 요청으로 읽고(postback 페이지 넘김은 사이트가 거부하므로 사용 안 함), 요청 간격 0.35초 이상·세션 캐시·작은 패키지만 사전 확인. 판매·영업 목적으로 고객 PC 다수에 쓰는 경우는 Microsoft 조건을 직접 확인 권장(카탈로그 FAQ는 회사 네트워크 배포 용도를 언급) | 반영 (v0.25) · 확인 필요 |
| v0.25 Dell·HP·Lenovo 제조사 드라이버 카탈로그는 넣지 않음: Dell 사이트 약관 §4.2(로봇·데이터 수집 도구 제외), Lenovo 약관(자동화 스크립트 금지·내부 업무 목적), HP 약관(라이선스 동의 전 설치 금지 — 무인 압축 해제는 동의 화면을 건너뜀), 업무용 모델만 지원, 모델당 1~2GB. 대신 칩 제조사 공식 페이지를 사용자가 직접 여는 메뉴만 제공 | 반영 (v0.25) |
| v0.25 전체 자동 설치: Windows 보안 경고(서명 안 된 드라이버)를 대신 누르지 않음, 자동 선택은 Microsoft 서명 드라이버만(게시자 확인 창이 뜨지 않음), 라이선스 동의가 필요한 Windows Update 항목은 대신 동의하지 않고 모두 건너뜀. `--accept-terms`는 이 프로그램의 처음 실행 안내에만 해당하며 실행한 관리자의 동의로 기록 | 반영 (v0.25) |
| v0.25 최종 빌드를 REA로 정적 검사: 참조는 .NET Framework 어셈블리뿐, 포함 리소스 0개, 네이티브 호출 15개 모두 Windows 시스템 DLL → 프로그램 안에 드라이버·다른 회사 코드 없음 (ev_ef8f6039…, ev_62bd64f2…) | 확인 (v0.25) |
| v0.25 REA 대상은 GPL인 SDIO와 우리 프로그램뿐. Windows DLL·제조사 도구(Dell Command Update, HP Image Assistant, Lenovo System Update 등)는 사용권상 역분석하지 않음 | 반영 (v0.25) |

## 3-1. v0.26에서 추가·변경된 부분의 검토

| 항목 | 판단·조치 |
|---|---|
| **USB에 드라이버 담기** (인터넷 연결용 모음 · 등록 모델 · 다른 PC의 장치 목록 요청 · 이 PC 포맷 전 준비) | 1절 C(사용자 본인이 Microsoft 서버에서 직접 받아 본인 PC용으로 USB에 저장)와 B(본인 PC 백업)에 해당. 프로그램 제작자는 파일을 제공하지 않음. DB 패키지는 SHA-256 고정, 카탈로그 패키지는 Microsoft가 공개한 해시·서명 확인. 각 폴더와 USB 최상위 README에 "본인 PC 복구용, 다른 사람에게 배포 금지" 명시, 받기 화면에도 같은 문구 표시 |
| 인터넷 연결용 드라이버 모음의 아이폰 USB 테더링 드라이버 (Apple Mobile Device USB / Apple Net) | 다른 제조사 드라이버와 같음: Microsoft Update 카탈로그에 Apple이 올린 패키지를 사용자 PC가 Microsoft 서버에서 직접 받음. Apple 소프트웨어를 프로그램에 넣거나 재배포하지 않음 |
| 장치 목록 요청 파일 (인터넷 없는 PC가 USB에 저장) | 하드웨어 ID·문제 코드·드라이버 버전/날짜/INF 이름·CPU 이름(v0.36)·제조사/모델(이름을 못 읽는 PC는 사용자가 직접 적은 모델 이름)·Windows 버전만. 사용자 이름·PC 이름·파일 경로는 넣지 않음. 서버로 보내지 않고 사용자의 USB에만 저장. 처음 실행 안내에 명시 |
| 이전 Windows(Windows.old)의 드라이버 저장소 | 같은 PC에 예전에 설치돼 있던 본인 드라이버를 읽기만 함(1절 B와 같은 성격). 서명·장치 ID 확인은 동일 |
| 인터넷 연결 확인 | 인터넷이 없을 때 몇 초 간격으로 Microsoft 카탈로그 첫 페이지 또는 Windows가 쓰는 연결 확인 주소(msftconnecttest.com)에 내용 없는 요청만 보냄. 어떤 정보도 보내지 않음 |
| 공개 ZIP 구성 | 프로그램 소스·DB·설명서·라이선스만. 제작자용 연구 노트(SDIO 동작 분석 기록)·검증 기록·DB 수집 도구·테스트는 제작자용 ZIP에만 넣음. 소스 주석에서도 역분석 주소·Evidence ID를 뺌 |
| 화면의 제작자 도구 | 모델 장치 자료 추출·DB 갱신 연결 등은 Shift를 누른 채 '더보기'를 열 때만 보임(구독자 화면 단순화). 기능과 개인정보 처리 방식은 이전과 같음 |
| USB에 드라이버 담기 전 확인 (v0.34) | 받기 전에 "받은 드라이버는 내 PC에만 쓰고, 다른 사람에게 주지 않을게요"에 체크해야 [받기 시작]이 눌림. 안내 문구만 보여 주던 것을 사용자의 확인으로 바꿈(1절 C: 사용자 본인 사용 범위임을 사용자가 직접 확인) |
| 제작자 점검 자료 저장 (v0.30) | 제작자가 자기 시험용 PC에서 쓰는 기능. 제작자 비밀번호를 넣어야 동작하고, 가림 처리하지 않은 장치 목록·검색 결과·작업 기록·Windows 장치 설치 기록 끝부분을 그 PC에 ZIP 파일로 저장할 뿐 어디로도 보내지 않음. 구독자 PC에서 자료가 수집되거나 전송되는 일은 없음(전송 코드 자체가 없음). 비밀번호는 실수로 만드는 것을 막는 용도이며, 프로그램이 공개 소스이므로 보안 장치로 보지 않음 |
| REA 정적 검사 (v0.26 최종 빌드) | REA 6.5.0(관리 코드 정적 분석)으로 검사: 네이티브 호출 15개 모두 Windows 시스템 DLL(setupapi 10, cfgmgr32 2, newdev 1, kernel32 1, wintrust 1), 참조는 .NET Framework 어셈블리 10개뿐, 포함 리소스 0개 → 프로그램 안에 드라이버나 다른 회사 코드가 없음. 프로그램 문자열 속 인터넷 주소는 Microsoft 카탈로그·다운로드 서버·연결 확인 주소와, 사용자가 메뉴로 직접 여는 AMD·Intel·NVIDIA 드라이버 페이지뿐 (Evidence ev_9cb6d1e7…, ev_f3d90a09…, ev_e9c2eb2c…). 다운로드 허용 주소도 Microsoft 서버 두 곳으로 줄였음(이전 목록의 Intel 미러·GMKtec 파일 서버는 DB에서 쓰지 않았음) |

## 3-2. v0.27 검토

| 항목 | 판단 |
|---|---|
| SDIO 2.0.6(R889) 네 번째 분석 | 사용자가 공식 사이트에서 받은 GPL 배포본을 실행하지 않고 REA로 읽기만 함. 이번에 반영한 것은 'INF의 한 줄이 이상해도 나머지 장치는 읽는다', '날짜 구분자 - . 허용', '빠진 버전 자리는 0' 같은 동작(아이디어)뿐이고, 코드는 Microsoft INF 문법 기준으로 직접 작성 → 프로그램은 계속 MIT. 의사코드·Evidence는 빌드 PC에만 보관, 배포 ZIP에 없음 |
| REA 정적 검사 (v0.27 빌드) | 네이티브 호출 15개 모두 Windows 시스템 DLL, 참조는 .NET Framework 10개, 포함 리소스 0개 (ev_6e8be978…, ev_096602e0…) — v0.26과 같음 |
| 드라이버 파일 | 변화 없음: 공개 ZIP에 드라이버 없음, 다운로드는 Microsoft 서버 두 곳뿐 |

## 3-3. v0.28 검토

| 항목 | 판단 |
|---|---|
| [AMD 공식 드라이버 받기] · [인텔 드라이버 도우미] · [NVIDIA 드라이버 받기] 버튼 | 칩 제조사 공식 페이지를 사용자의 브라우저로 여는 것뿐. 프로그램은 제조사 설치 파일을 받거나 실행하지 않고, 약관(AMD EULA 등)에 대신 동의하지 않음. 사용자가 자기 PC용으로 제조사 사이트에서 직접 받으므로 재배포가 아님(2절 AMD 약관 §3과 충돌 없음) |
| 결과 묶음 표시 | 화면 문구만 바뀜. 설치 대상과 다운로드 경로(Microsoft 서버 두 곳)는 그대로 |
| REA 정적 검사 (v0.28 빌드) | 네이티브 호출 15개 모두 Windows 시스템 DLL, 참조 .NET Framework 10개, 포함 리소스 0개, 문자열 속 웹 주소는 Microsoft·AMD·인텔·NVIDIA 공식 주소뿐 (ev_ec265dcc…, ev_ca314020…, ev_e0adf902…) |

## 3-4. v0.29 검토

| 항목 | 판단 |
|---|---|
| [AMD Software 받기] (AMD 그래픽 설정 앱) | AMD 공식 페이지를 브라우저로 열기만 함. AMD는 "AMD.com 밖의 사이트를 통한 다운로드는 허용하지 않는다"며 AMD 웹페이지에서 누른 다운로드만 받게 함([AMD 안내](https://www.amd.com/en/support/kb/faq/download-incomplete)) → 프로그램이 대신 받는 기능(주소·리퍼러를 꾸며 받기)은 넣지 않음. Adrenalin 설치 프로그램의 약관 동의도 사용자가 AMD 창에서 직접 |
| Microsoft 이용약관 (카탈로그 조회) | 2026-11-05 확인한 [Microsoft Terms of Use](https://www.microsoft.com/en-us/legal/terms-of-use): 서비스는 개인·비상업적 이용, 서버를 "damage, disable, overburden, or impair"하지 말 것, 내려받은 소프트웨어는 함께 오는 라이선스를 따름, 웹 스크래핑 금지 문구는 AI 서비스 대상. 프로그램은 각자 자기 PC용 조회만 하고 요청 속도를 제한하며 라이선스에 대신 동의하지 않음. 판매용 PC에 대량으로 설치하는 것은 '상업적 이용'이라 별도 판단 필요(1절 D) |
| REA 정적 검사 (v0.29 빌드) | VALIDATION.txt v0.29 항목 |

## 3-5. v0.30 검토

| 항목 | 판단 |
|---|---|
| 이어받기(HTTP Range) | 받는 곳은 그대로 Microsoft 서버 두 곳뿐. 끊긴 파일을 이어받는 표준 HTTP 기능이며 재시도는 파일당 최대 4번, 사이에 2·4·6초 쉼. 받은 파일은 전과 같이 SHA-256·서명 확인 후에만 사용 |
| 링크 검사에 추가한 Windows 호출 | kernel32 `FindFirstFileW`·`FindClose` (문서화된 공개 API)로 폴더가 심볼릭 링크인지 확인. Windows DLL 분석·비공개 기능 사용 없음 |
| 시계 오류 안내 | Microsoft 연결 확인 응답의 Date 헤더와 PC 시계를 비교할 뿐, 시계를 대신 바꾸지 않음(Windows 설정 화면을 열어 줌) |
| 메뉴·문구·설치 순서 변경 | 다운로드 경로, 라이선스 동의, 보안 경고 처리 방식은 그대로(대신 누르거나 동의하지 않음). 공개 ZIP 구성도 그대로(드라이버·EXE 없음) + version.txt |
| REA 정적 검사 (v0.30 빌드) | VALIDATION.txt v0.30 항목 |

## 4. 운영 체크리스트

1. 유튜브 배포 ZIP: 대화에서 받은 `…-public.zip`을 그대로 올리거나, 직접 만들 때는 `tools\MAKE-DISTRIBUTION.cmd -Public` → `offline-pack\` 비움을 검사하고 ZIP 생성. USB 드라이버 모음 폴더는 절대 함께 올리지 않음.
2. 판매 PC 동봉본: `tools\MAKE-DISTRIBUTION.cmd` (기본) → 랜팩 포함본. 웹에 올리지 않음.
3. 제조사가 재배포 금지를 통보하면 `tools\collect_catalog.py --remove-id`로 DB에서 제거 후 재배포.
4. 코드 서명 인증서 확보 후 `tools\Sign-Release.ps1` → `tools\Verify-Release.ps1`.
