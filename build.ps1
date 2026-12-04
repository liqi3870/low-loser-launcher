# 补齐沙箱环境缺失的标准 Windows 环境变量（缺失会导致 NuGet "path1 null" 报错），再执行 dotnet build
$u = $env:USERPROFILE
if (-not $env:APPDATA)         { $env:APPDATA         = Join-Path $u 'AppData\Roaming' }
if (-not $env:LOCALAPPDATA)    { $env:LOCALAPPDATA    = Join-Path $u 'AppData\Local' }
if (-not $env:ProgramData)     { $env:ProgramData     = 'C:\ProgramData' }
if (-not $env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE = 'C:\ProgramData' }
if (-not $env:ProgramFiles)    { $env:ProgramFiles    = 'C:\Program Files' }
if (-not ${env:ProgramFiles(x86)}) { ${env:ProgramFiles(x86)} = 'C:\Program Files (x86)' }
if (-not $env:CommonProgramFiles) { $env:CommonProgramFiles = 'C:\Program Files\Common Files' }
if (-not $env:SystemRoot)      { $env:SystemRoot      = 'C:\Windows' }

$proj = 'D:\loomywork\WpfJavaLauncher\WpfJavaLauncher.csproj'
dotnet build $proj -nologo -clp:ErrorsOnly
