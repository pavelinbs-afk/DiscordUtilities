param(
    [ValidateSet("single", "folder", "build")]
    [string]$Mode = "single"
)

$project = Join-Path $PSScriptRoot "src\DiscordUtilities.App\DiscordUtilities.App.csproj"
$publishDir = Join-Path $PSScriptRoot "publish"

function Stop-DiscordUtilities {
    $procs = Get-Process -Name "DiscordUtilities" -ErrorAction SilentlyContinue
    if (-not $procs) { return }

    Write-Host "Закрываю запущенный DiscordUtilities, чтобы можно было перезаписать exe..."
    $procs | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1

    # На случай, если файл ещё держит антивирус/проводник
    $exe = Join-Path $publishDir "DiscordUtilities.exe"
    if (Test-Path $exe) {
        for ($i = 0; $i -lt 10; $i++) {
            try {
                [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Dispose()
                break
            } catch {
                Start-Sleep -Milliseconds 300
            }
        }
    }
}

Stop-DiscordUtilities

switch ($Mode) {
    "build" {
        dotnet build $project -c Release
        Write-Host ""
        Write-Host "Готово: src\DiscordUtilities.App\bin\Release\net10.0-windows10.0.19041.0\DiscordUtilities.exe"
        Write-Host "Нужен установленный .NET 10."
    }
    "folder" {
        dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishDir `
            -p:PublishSingleFile=false
        Write-Host ""
        Write-Host "Готово: publish\DiscordUtilities.exe (+ файлы рядом)"
    }
    default {
        dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishDir `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
        Write-Host ""
        Write-Host "Готово: publish\DiscordUtilities.exe (один файл)"
    }
}
