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
  !insertmacro StopLmmSidecars
!macroend

!macro NSIS_HOOK_PREUNINSTALL
  !insertmacro StopLmmSidecars
!macroend
