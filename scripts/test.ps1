$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

    & dotnet build PoEBot.sln -v:minimal
    if ($LASTEXITCODE -ne 0) {
        throw "Solution build failed with exit code $LASTEXITCODE."
    }

    $failed = @()
    $testProjects = Get-ChildItem -Path (Join-Path $root 'tests') -Recurse -Filter '*.csproj' |
        Sort-Object FullName

    foreach ($project in $testProjects) {
        & dotnet run --project $project.FullName --no-build
        if ($LASTEXITCODE -ne 0) {
            $failed += $project.Name
        }
    }

    if ($failed.Count -gt 0) {
        Write-Host "Failed test projects: $($failed -join ', ')" -ForegroundColor Red
        exit 1
    }

    Write-Host 'All test projects passed.' -ForegroundColor Green
}
finally {
    Pop-Location
}
