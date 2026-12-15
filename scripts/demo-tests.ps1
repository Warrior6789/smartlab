# Chạy test SmartLabKit cho người xem (bảo vệ đồ án, demo): unit, API, web, toàn bộ, và chứng minh test bắt lỗi.
# Khi mở, script kiểm tra máy: thiếu công cụ nào thì hướng dẫn tải, cài (bằng winget nếu có) rồi kiểm tra lại.
#
# Cách dùng (Windows 10/11, Windows PowerShell 5.1 hoặc PowerShell 7): chỉ cần file này, đặt ở đâu cũng được.
#   powershell -ExecutionPolicy Bypass -File demo-tests.ps1                 menu chạy test
#   powershell -ExecutionPolicy Bypass -File demo-tests.ps1 -Check          chỉ kiểm tra máy và hướng dẫn cài đặt
#   tham số thêm: -Repo <repo backend>  -WebDir <thư mục web>
#
# Cần: git và .NET 8 (bắt buộc) -> mục 1, 5, 6 (unit test, không cần Docker).
#      Docker Desktop đang chạy  -> thêm mục 2 (API test) và 4 (toàn bộ).
#      Node.js 20+ và Chrome/Edge -> thêm mục 3 (web test).
# Repo backend (github.com/Warrior6789/smartlab, nhánh dev) lấy theo thứ tự: -Repo, thư mục cha của script (khi script
# nằm trong scripts/ của repo), thư mục đang đứng, thư mục cạnh script. Không có thì script hỏi để clone về cạnh nó.
# Repo web (github.com/SmartLabKit/FE, tag release-1.0) lấy theo thứ tự: -WebDir, biến SMARTLAB_WEB_DIR, thư mục cạnh
# repo backend (SmartLabKit-FE*, FE). Không có thì script hỏi để clone và cài thư viện.
param([string]$Repo, [string]$WebDir, [switch]$Check)

$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$BeRepo = 'https://github.com/Warrior6789/smartlab.git'
$BeBranch = 'dev'
$FeRepo = 'https://github.com/SmartLabKit/FE.git'

function Say($text, $color = 'Gray') { Write-Host $text -ForegroundColor $color }
function Has($cmd) { [bool](Get-Command $cmd -ErrorAction SilentlyContinue) }
function Ask($question) { (Read-Host "$question (Y/n)") -notmatch '^[nN]' }
function Refresh-Path {   # công cụ vừa cài dùng được ngay, không phải mở lại PowerShell
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
}

# ------------------------------------------------------------------ kiểm tra máy và hướng dẫn cài đặt
function Find-Browser {
    $chrome = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe",
                "$env:LOCALAPPDATA\Google\Chrome\Application\chrome.exe")
    if ($chrome | Where-Object { $_ -and (Test-Path $_) }) { return 'chrome' }
    $edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe")
    if ($edge | Where-Object { $_ -and (Test-Path $_) }) { return 'msedge' }
    return $null
}
$DockerExe = Join-Path $env:ProgramFiles 'Docker\Docker\Docker Desktop.exe'
function Docker-State {   # 'ok' | 'stopped' | 'missing'
    if (-not (Has 'docker') -and -not (Test-Path $DockerExe)) { return 'missing' }
    if (Has 'docker') { docker info --format '{{.ServerVersion}}' *> $null; if ($LASTEXITCODE -eq 0) { return 'ok' } }
    return 'stopped'
}
function Dotnet-State {   # 'ok' | 'runtime' (có SDK mới hơn, thiếu runtime ASP.NET Core 8) | 'missing'
    if (-not (Has 'dotnet')) { return 'missing' }
    $sdk = (dotnet --list-sdks) | Where-Object { [int](($_ -split '\.')[0]) -ge 8 }
    if (-not $sdk) { return 'missing' }
    if ((dotnet --list-runtimes) -match '^Microsoft\.AspNetCore\.App 8\.') { return 'ok' }
    return 'runtime'
}
function Node-Major { if (Has 'node') { [int]((node --version) -replace '^v(\d+).*', '$1') } else { 0 } }

# Mỗi công cụ: tên, dùng cho, cách kiểm tra (trả về $null khi đủ, hoặc lý do thiếu), gói winget, trang tải, các bước tay.
$Tools = @(
    @{ Name = 'git'; For = 'bắt buộc (lấy code)'; Required = $true
       Test = { if (Has 'git') { $null } else { 'chưa cài' } }
       Winget = 'Git.Git'; Url = 'https://git-scm.com/download/win'
       Steps = 'Tải bản 64-bit, cài với các lựa chọn mặc định (Next đến hết).' },
    @{ Name = '.NET 8'; For = 'bắt buộc (build và chạy test)'; Required = $true
       Test = { switch (Dotnet-State) { 'ok' { $null } 'runtime' { 'có .NET SDK mới hơn nhưng thiếu ASP.NET Core Runtime 8' } default { 'chưa cài .NET SDK 8' } } }
       Winget = { if ((Dotnet-State) -eq 'runtime') { 'Microsoft.DotNet.AspNetCore.8' } else { 'Microsoft.DotNet.SDK.8' } }
       Url = 'https://dotnet.microsoft.com/download/dotnet/8.0'
       Steps = 'Ở cột SDK 8.0.x, tải "Windows x64 Installer" rồi cài (nếu đã có SDK 9/10 thì chỉ cần "ASP.NET Core Runtime 8" bản Windows x64).' },
    @{ Name = 'Docker Desktop'; For = 'mục 2, 3, 4 (PostgreSQL thật cho API test và web test)'; Required = $false
       Test = { switch (Docker-State) { 'ok' { $null } 'stopped' { 'đã cài nhưng chưa chạy' } default { 'chưa cài' } } }
       Winget = 'Docker.DockerDesktop'; Url = 'https://www.docker.com/products/docker-desktop/'
       Steps = "1. Tải Docker Desktop for Windows (AMD64), cài với lựa chọn 'Use WSL 2' (mặc định).`n" +
               "   2. Nếu máy báo thiếu WSL: mở PowerShell bằng 'Run as administrator', gõ  wsl --install  rồi khởi động lại máy.`n" +
               "   3. Khởi động lại Windows sau khi cài, mở Docker Desktop, bấm Accept, chọn 'Continue without signing in'.`n" +
               "   4. Đợi góc dưới bên trái báo 'Engine running' (1-2 phút) rồi chạy lại script.`n" +
               "   Lưu ý: cần bật ảo hóa (Virtualization) trong BIOS; máy nên có từ 8 GB RAM." },
    @{ Name = 'Node.js 20+'; For = 'mục 3 (chạy web app cho web test)'; Required = $false
       Test = { $m = Node-Major; if ($m -ge 20) { $null } elseif ($m -gt 0) { "đang là Node $m, cần 20 trở lên" } else { 'chưa cài' } }
       Winget = 'OpenJS.NodeJS.LTS'; Url = 'https://nodejs.org/'
       Steps = 'Tải bản LTS (Windows Installer .msi), cài với các lựa chọn mặc định.' },
    @{ Name = 'Chrome hoặc Edge'; For = 'mục 3 (trình duyệt cho web test)'; Required = $false
       Test = { if (Find-Browser) { $null } else { 'không thấy Chrome hoặc Edge' } }
       Winget = 'Google.Chrome'; Url = 'https://www.google.com/chrome/'
       Steps = 'Tải và cài Google Chrome.' }
)

function Tool-Status($t) { & $t.Test }
function Show-Status {
    Say "`nKiểm tra máy:" White
    foreach ($t in $Tools) {
        $why = Tool-Status $t
        if ($why) { Say ("  [THIẾU] {0,-17} {1}  -> cần cho {2}" -f $t.Name, $why, $t.For) $(if ($t.Required) { 'Red' } else { 'Yellow' }) }
        else { Say ("  [OK]    {0,-17} {1}" -f $t.Name, $t.For) Green }
    }
    $ramGb = [math]::Round((Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).TotalPhysicalMemory / 1GB)
    if ($ramGb -and $ramGb -lt 8) { Say "  [CHÚ Ý] RAM $ramGb GB: Docker và web test có thể chậm; nên đóng bớt ứng dụng khác." Yellow }
}
function Start-Docker {
    if (-not (Test-Path $DockerExe)) { return }
    if (-not (Ask 'Docker Desktop chưa chạy. Mở Docker Desktop và đợi nó sẵn sàng?')) { return }
    Start-Process $DockerExe
    Say 'Đang đợi Docker Desktop (tối đa 3 phút; lần đầu mở hãy bấm Accept trong cửa sổ Docker)...' DarkGray
    for ($i = 0; $i -lt 36; $i++) {
        Start-Sleep -Seconds 5
        Refresh-Path
        if ((Docker-State) -eq 'ok') { Say 'Docker đã sẵn sàng.' Green; return }
    }
    Say 'Docker chưa sẵn sàng. Mở Docker Desktop, đợi "Engine running" rồi chạy lại.' Yellow
}
function Install-Tool($t) {
    $why = Tool-Status $t
    if (-not $why) { return }
    Say "`n$($t.Name): $why. Dùng cho: $($t.For)." Yellow
    if ($t.Name -eq 'Docker Desktop' -and $why -like '*chưa chạy*') { Start-Docker; return }
    $id = if ($t.Winget -is [scriptblock]) { & $t.Winget } else { $t.Winget }
    if ((Has 'winget') -and (Ask "Cài $($t.Name) tự động bằng winget (gói $id)?")) {
        Say "winget install --id $id  (Windows có thể hỏi quyền Administrator: bấm Yes)" DarkGray
        winget install -e --id $id --accept-package-agreements --accept-source-agreements
        Refresh-Path
        $why = Tool-Status $t
        if (-not $why) { Say "$($t.Name): đã cài xong." Green; return }
        if ($t.Name -eq 'Docker Desktop') {
            Say 'Docker Desktop đã cài. Khởi động lại Windows, mở Docker Desktop, đợi "Engine running" rồi chạy lại script.' Yellow
            Say "   $($t.Steps)"; return
        }
        Say "$($t.Name) vẫn chưa dùng được ($why). Đóng PowerShell, mở lại rồi chạy lại script; nếu vẫn thiếu thì cài tay:" Yellow
    }
    else { Say 'Cài tay:' White }
    Say "   Trang tải: $($t.Url)" White
    Say "   $($t.Steps)" White
    if (Ask 'Mở trang tải trong trình duyệt?') { Start-Process $t.Url }
}
function Check-Setup([switch]$All) {
    Show-Status
    $missing = $Tools | Where-Object { Tool-Status $_ }
    if (-not $missing) { Say 'Máy đã đủ để chạy mọi mục.' Green; return }
    $todo = if ($All) { $missing } else { $missing | Where-Object { $_.Required } }
    foreach ($t in $todo) { Install-Tool $t }
    if (-not $All -and ($missing | Where-Object { -not $_.Required })) {
        Say "`nCác mục cần công cụ còn thiếu sẽ báo khi chọn. Chọn 7 trong menu để được hướng dẫn cài." DarkGray
    }
    if ($Tools | Where-Object { $_.Required -and (Tool-Status $_) }) {
        Say "`nCòn thiếu công cụ bắt buộc (git, .NET 8). Cài xong thì mở lại PowerShell và chạy lại script." Red
        exit 1
    }
}

Check-Setup -All:$Check
if ($Check) { Show-Status; exit 0 }

# ------------------------------------------------------------------ code backend
function Is-Backend($dir) { $dir -and (Test-Path (Join-Path $dir 'SmartLab.Tests/SmartLab.Tests.csproj')) }
function Find-Repo {
    if ($Repo) { if (Is-Backend $Repo) { return (Resolve-Path $Repo).Path }; Say "$Repo không phải repo backend SmartLabKit." Red; exit 1 }
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
    foreach ($d in @((Split-Path $here -Parent), (Get-Location).Path, $here)) { if (Is-Backend $d) { return $d } }
    $hit = Get-ChildItem $here -Directory -ErrorAction SilentlyContinue | Where-Object { Is-Backend $_.FullName } | Select-Object -First 1
    if ($hit) { return $hit.FullName }
    $target = Join-Path $here 'smartlab'
    if (-not (Ask "Chưa có code backend. Clone $BeRepo (nhánh $BeBranch) vào $target ?")) { exit 1 }
    git clone --branch $BeBranch $BeRepo $target
    if ($LASTEXITCODE -ne 0 -or -not (Is-Backend $target)) { Say 'Clone lỗi: kiểm tra mạng rồi chạy lại.' Red; exit 1 }
    return $target
}
$Repo = Find-Repo
$Rule = Join-Path $Repo 'SmartLab.BLL/Validators/Inventory/CreateCabinetRequestValidator.cs'
Set-Location $Repo
Say "Repo backend: $Repo" DarkGray

function Check-Docker {
    $state = Docker-State
    if ($state -eq 'stopped') { Start-Docker; $state = Docker-State }
    if ($state -eq 'ok') { return $true }
    Say 'Mục này cần Docker Desktop đang chạy. Chọn 7 để được hướng dẫn cài; không có Docker vẫn chạy được mục 1, 5, 6.' Red
    return $false
}
function Find-WebDir {
    if ($script:WebDir) { return $script:WebDir }
    if ($env:SMARTLAB_WEB_DIR) { return $env:SMARTLAB_WEB_DIR }
    $parent = Split-Path $Repo -Parent
    $hit = Get-ChildItem $parent -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like 'SmartLabKit-FE*' -or $_.Name -eq 'FE' } |
        Where-Object { Test-Path (Join-Path $_.FullName 'package.json') } |
        Sort-Object { (git -C $_.FullName tag --points-at HEAD 2>$null) -notcontains 'release-1.0' }, Name |   # release 1.0 first
        Select-Object -First 1
    if ($hit) { return $hit.FullName }
    $target = Join-Path $parent 'SmartLabKit-FE'
    if (-not (Ask "Chưa có web app. Clone $FeRepo (tag release-1.0) vào $target ?")) { return $null }
    git clone --depth 1 --branch release-1.0 $FeRepo $target
    if ($LASTEXITCODE -ne 0) { return $null }
    return $target
}
function Prepare-Web {
    if ((Node-Major) -lt 20) { Say 'Web test cần Node.js 20+. Chọn 7 để được hướng dẫn cài.' Red; return $false }
    $dir = Find-WebDir
    if (-not $dir -or -not (Test-Path (Join-Path $dir 'package.json'))) { Say 'Không tìm thấy web app; chạy lại với -WebDir <thư mục web>.' Red; return $false }
    if (-not (Test-Path (Join-Path $dir 'node_modules/vite'))) {
        Say "Cài thư viện web (npm ci) trong $dir ..." DarkGray
        Push-Location $dir; npm ci --no-audit --no-fund; $ok = $LASTEXITCODE -eq 0; Pop-Location
        if (-not $ok) { Say 'npm ci lỗi.' Red; return $false }
    }
    $browser = Find-Browser
    if (-not $browser) { Say 'Web test cần Chrome hoặc Edge. Chọn 7 để được hướng dẫn cài.' Red; return $false }
    $script:WebDir = $dir
    $env:SMARTLAB_WEB_DIR = $dir; $env:PLAYWRIGHT_CHANNEL = $browser
    Say "Web app: $dir   Trình duyệt: $browser" DarkGray
    return $true
}
function Clear-WebEnv { Remove-Item Env:HEADED, Env:SMARTLAB_WEB_DIR, Env:PLAYWRIGHT_CHANNEL, Env:SLOWMO, Env:UI_HOLD_MS -ErrorAction SilentlyContinue }

function Run-Tests($filter, $title) {
    Say "`n=== $title ===" Cyan
    Say "dotnet test SmartLab.Tests --filter `"$filter`"" DarkGray
    dotnet test SmartLab.Tests --no-build --filter $filter --logger 'console;verbosity=normal' |
        Select-String -Pattern '^\s+(Passed|Failed|Skipped) SmartLab\.|Passed!|Failed!|Total tests|^\s+(Passed|Failed): |Expected|Actual|unexpected' |
        ForEach-Object { $_.Line }
}

# ------------------------------------------------------------------ 40 web test = main + alternative của 20 feature
$WebTests = [ordered]@{
  'WF-01' = @('Wf01SystemTests', 'Thiết lập Lab, tủ, danh mục linh kiện và nhập kho', @(
    'F-13 main  Inventory Manager thêm tủ mới cho LAB-01; tủ được cấp mã LAB-01-Txx',
    'F-13 alt   Sửa tên một tủ còn trống và chuyển sang "Ngừng hoạt động"',
    'F-02 main  Khai báo linh kiện giá trị cao (có serial, bảo hành) thuộc LAB-01',
    'F-02 alt   Sửa thông tin một linh kiện rồi lưu',
    'F-03 main  Phiếu nhập kho thêm vật tư tiêu hao vào tủ đã chọn; tồn kho tăng',
    'F-03 alt   Nhập linh kiện tái sử dụng được tặng; mỗi cái thành một unit có mã',
    'F-04 main  Lab Staff chuyển vật tư tiêu hao sang tủ khác; tổng của Lab không đổi',
    'F-04 alt   Lab Staff chuyển một unit giữa hai tủ tái sử dụng'))
  'WF-02' = @('Wf02SystemTests', 'Học kỳ, lớp, giảng viên và danh sách sinh viên', @(
    'F-14 main  Admin tạo lớp với mã lớp và sĩ số',
    'F-14 alt   Tạo lớp không nhập mã; hệ thống tự sinh mã theo môn',
    'F-15 main  Admin gán giảng viên mới cho lớp',
    'F-15 alt   Admin thay giảng viên bằng một giảng viên đã có',
    'F-16 main  Admin nhập danh sách sinh viên từ file Excel',
    'F-16 alt   Admin thêm tay một sinh viên vào lớp'))
  'WF-03' = @('Wf03SystemTests', 'Nhóm, đề tài, mượn và trả linh kiện', @(
    'F-05 main  Sinh viên tạo nhóm và thành trưởng nhóm',
    'F-05 alt   Bạn cùng lớp được mời, chấp nhận và vào nhóm',
    'F-06 main  Trưởng nhóm đăng ký đề tài và gửi đơn mượn',
    'F-06 alt   Trưởng nhóm rút đề tài đang chờ duyệt',
    'F-07 main  Giảng viên duyệt đơn đúng số lượng xin',
    'F-07 alt   Giảng viên giảm số lượng kèm nhận xét',
    'F-08 main  Lab Staff nhận đơn và hẹn ngày lấy',
    'F-08 alt   Lab Staff dời ngày lấy',
    'F-09 main  Bàn giao sau khi thẻ sinh viên khớp (AI kiểm tra thẻ)',
    'F-09 alt   Thẻ không khớp: vẫn bàn giao nhưng phải ghi lý do',
    'F-12 main  Người mượn thấy nhắc hạn trả 7 ngày trước hạn',
    'F-12 alt   Đơn quá hạn hiện trong danh sách quá hạn của Lab',
    'F-10 main  Lab nhận trả đủ; đơn mượn được đóng',
    'F-10 alt   Người mượn gửi phiếu trả cho mọi dòng linh kiện'))
  'WF-04' = @('Wf04SystemTests', 'Kiểm kê tủ và đối soát tồn kho', @(
    'F-17 main  Lab Staff bắt đầu kiểm kê một tủ',
    'F-17 alt   Bản đếm nháp được giữ lại cho đến khi gửi',
    'F-19 main  Lab Staff gửi kết quả đếm; tồn kho chờ duyệt, chưa đổi',
    'F-19 alt   Hủy đợt kiểm kê đang làm; tồn kho không đổi',
    'F-18 main  Inventory Manager duyệt; tồn kho lấy theo số đếm',
    'F-18 alt   Inventory Manager trả lại bản đếm kèm lý do'))
  'WF-05' = @('Wf05SystemTests', 'Báo cáo mượn và tồn kho', @(
    'F-20 main  Báo cáo mượn đếm đơn đã bàn giao trong kỳ',
    'F-20 alt   Kỳ không có bàn giao: lớp có 0 đơn, 0 lần giao trong kỳ',
    'F-21 main  Giảng viên xem mức dùng của lớp, đếm theo nhóm',
    'F-21 alt   Giảng viên chỉ thấy lớp của mình',
    'F-22 main  Báo cáo tồn kho hiện số lượng trong các tủ',
    'F-22 alt   Lọc "hết hàng" ra linh kiện không còn unit sẵn có'))
}

function Run-Web($keys, $slow) {
    $env:HEADED = '1'
    if ($slow) { $env:SLOWMO = '500'; $env:UI_HOLD_MS = '2000' }
    foreach ($k in $keys) {
        $cls, $title, $cases = $WebTests[$k]
        Say "`n$k  $title  ($($cases.Count) test)" Yellow
        $cases | ForEach-Object { Say "   - $_" White }
        Say '   Mỗi test: trình duyệt tự thao tác trên web, sau đó test đọc lại database để kiểm tra dữ liệu đã lưu đúng.' DarkGray
        Read-Host 'Enter để chạy' | Out-Null
        Run-Tests "FullyQualifiedName~Ui.$cls" "Web test $k"
    }
}

# ------------------------------------------------------------------ menu
Say 'Build test project (lần đầu mất vài phút)...' DarkGray
dotnet build SmartLab.Tests -v q | Select-Object -Last 2
if ($LASTEXITCODE -ne 0) { Say 'Build lỗi: xem thông báo ở trên (thường do thiếu .NET 8 hoặc mất mạng khi tải thư viện).' Red; exit 1 }

while ($true) {
    Say "`n1. Unit test của một feature (vài giây, không cần database)" White
    Say '2. API test với PostgreSQL thật trong Docker (khoảng 20 giây)' White
    Say '3. Web test: trình duyệt tự mở và tự thao tác, chọn theo workflow (40 test)' White
    Say '4. Toàn bộ test suite như CI (khoảng 5-10 phút)' White
    Say '5. Chứng minh test bắt lỗi: sửa tạm rule tên tủ 100 -> 101 ký tự, chạy test, rồi trả lại' White
    Say '6. Tất cả unit test, không cần Docker (346 test, vài giây)' White
    Say '7. Kiểm tra máy và hướng dẫn cài công cụ còn thiếu (Docker, Node.js, trình duyệt)' White
    Say '0. Thoát' White
    switch ((Read-Host 'Chọn').Trim()) {
        '1' {
            $f = Read-Host 'Feature (vd F13, F02, F20; Enter = F13)'
            if (-not $f) { $f = 'F13' }
            Run-Tests "FullyQualifiedName~SmartLab.Tests.Rules.$($f.ToUpper())" "Unit test (component) của $f"
        }
        '2' {
            if (Check-Docker) {
                Run-Tests 'FullyQualifiedName~Commitment.FeatureTests.F13|FullyQualifiedName~Commitment.TransitionTests.TR01' 'API test: phân quyền F-13 và chuyển trạng thái TR-01'
            }
        }
        '3' {
            if ((Check-Docker) -and (Prepare-Web)) {
                Say "`nWeb test (40 test = main + alternative của 20 feature):" White
                $WebTests.Keys | ForEach-Object { Say "   $_  $($WebTests[$_][1])  ($($WebTests[$_][2].Count) test)" White }
                Say '   A      Cả 5 workflow' White
                $w = (Read-Host 'Chọn workflow (vd WF-03, hoặc A)').Trim().ToUpper()
                if ($w -match '^\d$') { $w = "WF-0$w" }
                $keys = if ($w -eq 'A') { @($WebTests.Keys) } elseif ($WebTests.Contains($w)) { @($w) } else { @() }
                if ($keys.Count -eq 0) { Say 'Không có workflow đó.' Red }
                else { Run-Web $keys ((Read-Host 'Chạy chậm để dễ theo dõi? (Y/n)') -notmatch '^[nN]') }
            }
            Clear-WebEnv
        }
        '6' { Run-Tests 'FullyQualifiedName!~SmartLab.Tests.Integration&FullyQualifiedName!~SmartLab.Tests.Ui' 'Tất cả unit test (không cần Docker)' }
        '4' {
            if (-not (Check-Docker)) {
                Say 'Không có Docker: API test và web test cần PostgreSQL trong Docker. Chạy tất cả unit test thay thế.' Yellow
                Run-Tests 'FullyQualifiedName!~SmartLab.Tests.Integration&FullyQualifiedName!~SmartLab.Tests.Ui' 'Tất cả unit test (không cần Docker)'
            }
            else {
                if (-not (Prepare-Web)) { Say 'Chạy không có web test (40 web test sẽ bị bỏ qua).' Yellow }
                Run-Tests 'FullyQualifiedName~SmartLab.Tests' 'Toàn bộ test suite'
            }
            Clear-WebEnv
        }
        '5' {
            if (git status --porcelain -- $Rule) { Say "$Rule đang có thay đổi chưa commit; bỏ qua để không mất code." Red; break }
            Say "`nSửa tạm: MaximumLength(100) -> MaximumLength(101) trong $Rule" Yellow
            $text = [IO.File]::ReadAllText($Rule)
            [IO.File]::WriteAllText($Rule, $text.Replace('MaximumLength(100)', 'MaximumLength(101)'))
            try {
                dotnet build SmartLab.Tests -v q | Select-Object -Last 1
                Run-Tests 'FullyQualifiedName~F13CabinetRuleTests' 'Sau khi sửa rule: test boundary phải FAILED'
            } finally {
                git checkout -- $Rule
                Say "`nĐã trả lại code gốc (git checkout)." Yellow
                dotnet build SmartLab.Tests -v q | Select-Object -Last 1
                Run-Tests 'FullyQualifiedName~F13CabinetRuleTests' 'Code gốc: test lại PASSED'
            }
        }
        '7' { Check-Setup -All; Show-Status }
        '0' { return }
        default { Say 'Chọn 0-7.' Red }
    }
}
