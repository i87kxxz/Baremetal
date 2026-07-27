@echo off
wpeinit
rem Bring up QEMU isa-serial as COM1 for host -serial file: capture
mode COM1 BAUD=115200 PARITY=N DATA=8 STOP=1 >NUL 2>&1
echo baremetal WinPE starting...
ver >COM1 2>NUL
echo baremetal WinPE starting...>COM1 2>NUL
if exist "X:\Baremetal\run-baremetal.ps1" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "X:\Baremetal\run-baremetal.ps1"
) else if exist "X:\Baremetal\run-provision.ps1" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "X:\Baremetal\run-provision.ps1"
) else (
  echo PROVISION_FAIL: missing run-baremetal.ps1>COM1 2>NUL
  echo missing X:\Baremetal\run-baremetal.ps1
  exit /b 1
)
set EXITCODE=%ERRORLEVEL%
if not "%EXITCODE%"=="0" (
  echo baremetal entry failed with exit %EXITCODE%
  echo PROVISION_FAIL>COM1 2>NUL
) else (
  echo baremetal finished.
  echo PROVISION_OK>COM1 2>NUL
)
exit /b %EXITCODE%
