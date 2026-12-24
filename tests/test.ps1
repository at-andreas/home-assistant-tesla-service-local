$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot/.."
try {
    $baseline = @{ lines = 54.16; branches = 66.39 }
    $run = "artifacts/results/$([guid]::NewGuid())"
    dotnet tool restore
    if ($LASTEXITCODE) { throw 'Tool restore failed' }
    dotnet test TeslaService.slnx -c Release --collect:"XPlat Code Coverage" --results-directory $run --logger trx
    if ($LASTEXITCODE) { throw 'Tests failed' }
    dotnet reportgenerator "-reports:$run/*/coverage.cobertura.xml" "-targetdir:artifacts/coverage" "-reporttypes:Html;TextSummary;Cobertura" "-assemblyfilters:+TeslaService"
    if ($LASTEXITCODE) { throw 'Report generation failed' }
    [xml]$xml = Get-Content artifacts/coverage/Cobertura.xml -Raw
    $confirmation = $xml.SelectSingleNode("//class[@name='ClimateCommandConfirmation']")
    if (!$confirmation -or $confirmation.GetAttribute('line-rate') -ne '1' -or
        $confirmation.GetAttribute('branch-rate') -ne '1') {
        throw 'ClimateCommandConfirmation must retain full line and branch coverage'
    }
    foreach ($metric in 'lines','branches') {
        $covered = [double]$xml.DocumentElement.GetAttribute("$metric-covered")
        $total = [double]$xml.DocumentElement.GetAttribute("$metric-valid")
        if ($total -le 0) { throw "Missing $metric coverage" }
        $percent = 100 * $covered / $total
        Write-Host "$metric $covered/$total ($([math]::Round($percent,3))%)"
        if ($percent -lt $baseline.$metric) { throw "$metric coverage below baseline" }
    }
} finally {
    Pop-Location
}
