!macro CheckWindowsRuntimePrerequisites
  ${Unless} ${Silent}
    !define _LMM_PRE_UID ${__LINE__}
    ; 1. Check Visual C++ 2015-2022 Redistributable (x64)
    SetRegView 64
    ClearErrors
    ReadRegDWORD $R1 HKLM "SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64" "Installed"
    SetRegView lastused
    ${If} $R1 != 1
    ${AndIfNot} ${FileExists} "$WINDIR\Sysnative\vcruntime140_1.dll"
    ${AndIfNot} ${FileExists} "$SYSDIR\vcruntime140_1.dll"
      MessageBox MB_YESNOCANCEL|MB_ICONEXCLAMATION \
        "检测到本机缺少「Microsoft Visual C++ 2015-2022 运行库 (x64)」，本地媒体服务与 AI 人脸检测可能无法正常启动。$\r$\n$\r$\n点击「是」立即打开微软官方下载页并退出当前安装；$\r$\n点击「否」跳过检查继续安装；$\r$\n点击「取消」退出安装。" \
        IDYES lmm_vc_yes_${_LMM_PRE_UID} IDNO lmm_vc_skip_${_LMM_PRE_UID}
      Abort
      lmm_vc_yes_${_LMM_PRE_UID}:
        ExecShell "open" "https://aka.ms/vs/17/release/vc_redist.x64.exe"
        Abort
      lmm_vc_skip_${_LMM_PRE_UID}:
    ${EndIf}

    ; 2. Check Microsoft Edge WebView2 Runtime (Evergreen)
    ClearErrors
    SetRegView 32
    ReadRegStr $R2 HKLM "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "pv"
    SetRegView lastused
    ${If} $R2 == ""
      ClearErrors
      ReadRegStr $R2 HKCU "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "pv"
    ${EndIf}
    ${If} $R2 == ""
      SetRegView 64
      ClearErrors
      ReadRegStr $R2 HKLM "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "pv"
      SetRegView lastused
    ${EndIf}
    ${If} $R2 == ""
      MessageBox MB_YESNOCANCEL|MB_ICONEXCLAMATION \
        "检测到本机尚未安装「Microsoft Edge WebView2 Runtime」，界面可能无法打开（联网状态下安装器后续也会尝试自动获取，离线环境需手动安装）。$\r$\n$\r$\n点击「是」打开微软 WebView2 官方下载页并退出安装；$\r$\n点击「否」继续安装（联网自动安装）；$\r$\n点击「取消」退出安装。" \
        IDYES lmm_wv_yes_${_LMM_PRE_UID} IDNO lmm_wv_skip_${_LMM_PRE_UID}
      Abort
      lmm_wv_yes_${_LMM_PRE_UID}:
        ExecShell "open" "https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/"
        Abort
      lmm_wv_skip_${_LMM_PRE_UID}:
    ${EndIf}
    !undef _LMM_PRE_UID
  ${EndUnless}
!macroend

!macro StopLmmSidecars
  ; Close the main desktop app first (using Tauri's standard prompt/kill macro)
  ; so it cannot respawn the Bridge sidecar while files are being replaced.
  !insertmacro CheckIfAppIsRunning "${MAINBINARYNAME}.exe" "${PRODUCTNAME}"

  ; Terminate any lingering Bridge / Migration sidecar processes that may still
  ; hold DLL locks under resources\bridge or resources\migration.
  !if "${INSTALLMODE}" == "currentUser"
    nsis_tauri_utils::FindProcessCurrentUser "LocalMediaManager.Bridge.exe"
    Pop $R0
    ${If} $R0 = 0
      nsis_tauri_utils::KillProcessCurrentUser "LocalMediaManager.Bridge.exe"
      Pop $R0
      Sleep 500
    ${EndIf}
    nsis_tauri_utils::FindProcessCurrentUser "LocalMediaManager.Migration.exe"
    Pop $R0
    ${If} $R0 = 0
      nsis_tauri_utils::KillProcessCurrentUser "LocalMediaManager.Migration.exe"
      Pop $R0
      Sleep 300
    ${EndIf}
  !else
    nsis_tauri_utils::FindProcess "LocalMediaManager.Bridge.exe"
    Pop $R0
    ${If} $R0 = 0
      nsis_tauri_utils::KillProcess "LocalMediaManager.Bridge.exe"
      Pop $R0
      Sleep 500
    ${EndIf}
    nsis_tauri_utils::FindProcess "LocalMediaManager.Migration.exe"
    Pop $R0
    ${If} $R0 = 0
      nsis_tauri_utils::KillProcess "LocalMediaManager.Migration.exe"
      Pop $R0
      Sleep 300
    ${EndIf}
  !endif
!macroend

!macro NSIS_HOOK_PREINSTALL
  !insertmacro CheckWindowsRuntimePrerequisites
  !insertmacro StopLmmSidecars
!macroend

!macro NSIS_HOOK_PREUNINSTALL
  !insertmacro StopLmmSidecars
!macroend