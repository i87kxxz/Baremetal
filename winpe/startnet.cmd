@echo off
wpeinit
rem COM1 is QEMU-only (-serial file:...). Real UEFI PCs often accept "mode COM1"
rem but fail redirects with "The system cannot find the file specified."
rem Enable only when X:\Baremetal\ENABLE_COM1 exists (QEMU smoke injects this).
set BM_COM1=0
if exist "X:\Baremetal\ENABLE_COM1" (
  mode COM1 BAUD=115200 PARITY=N DATA=8 STOP=1 >NUL 2>&1
  if not errorlevel 1 set BM_COM1=1
)

echo baremetal WinPE starting...
if "%BM_COM1%"=="1" (
  ver >COM1 2>NUL
  echo baremetal WinPE starting...>COM1 2>NUL
)

if exist "X:\Baremetal\run-baremetal.ps1" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "X:\Baremetal\run-baremetal.ps1"
) else if exist "X:\Baremetal\run-provision.ps1" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "X:\Baremetal\run-provision.ps1"
) else (
  echo missing X:\Baremetal\run-baremetal.ps1
  if "%BM_COM1%"=="1" (
    echo PROVISION_FAIL: missing run-baremetal.ps1>COM1 2>NUL
  )
  exit /b 1
)

set EXITCODE=%ERRORLEVEL%
if not "%EXITCODE%"=="0" (
  echo baremetal entry failed with exit %EXITCODE%
  if "%BM_COM1%"=="1" (
    echo PROVISION_FAIL>COM1 2>NUL
  )
) else (
  echo baremetal finished.
  if "%BM_COM1%"=="1" (
    echo PROVISION_OK>COM1 2>NUL
  )
)
exit /b %EXITCODE%
