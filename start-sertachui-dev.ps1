$ErrorActionPreference = 'Stop'

$uiDirectory = Join-Path $PSScriptRoot 'ui'
$viteEntry = Join-Path $uiDirectory 'node_modules\vite\bin\vite.js'
$projectFile = Join-Path $PSScriptRoot 'shell\SertachUI\SertachUI.csproj'

if (-not (Test-Path -LiteralPath $viteEntry -PathType Leaf)) {
    throw "Vite is not installed at '$viteEntry'. Run 'npm install' from the ui folder first."
}

if (-not (Test-Path -LiteralPath $projectFile -PathType Leaf)) {
    throw "Sertach UI project file was not found at '$projectFile'."
}

if (Get-Process -Name 'SertachUI' -ErrorAction SilentlyContinue) {
    throw 'Sertach UI is already running. Close it before starting the development version.'
}

$node = (Get-Command node.exe -ErrorAction Stop).Source
$dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
$viteProcess = $null
$startedVite = $false

try {
    $listeners = @(Get-NetTCPConnection -LocalPort 5173 -State Listen -ErrorAction SilentlyContinue)
    if ($listeners.Count -gt 0) {
        foreach ($listenerProcessId in ($listeners.OwningProcess | Select-Object -Unique)) {
            $listenerProcess = Get-CimInstance Win32_Process -Filter "ProcessId = $listenerProcessId"
            if ($listenerProcess.CommandLine -and
                $listenerProcess.CommandLine.IndexOf($viteEntry, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $viteProcess = Get-Process -Id $listenerProcessId -ErrorAction Stop
                break
            }
        }

        if ($null -eq $viteProcess) {
            throw 'Port 5173 is already used by another process. Stop it before starting Sertach UI development.'
        }

        Write-Host 'Using the existing Sertach UI Vite development server.'
    }
    else {
        $viteArguments = '"{0}" --host localhost --strictPort' -f $viteEntry
        $viteProcess = Start-Process `
            -FilePath $node `
            -ArgumentList $viteArguments `
            -WorkingDirectory $uiDirectory `
            -WindowStyle Hidden `
            -PassThru
        $startedVite = $true
    }

    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    $serverReady = $false
    $probeAddresses = @(
        [System.Net.IPAddress]::Loopback,
        [System.Net.IPAddress]::IPv6Loopback
    )

    while ([DateTime]::UtcNow -lt $deadline) {
        $viteProcess.Refresh()
        if ($viteProcess.HasExited) {
            throw "Vite stopped before becoming ready (exit code $($viteProcess.ExitCode))."
        }

        foreach ($probeAddress in $probeAddresses) {
            $client = [System.Net.Sockets.TcpClient]::new($probeAddress.AddressFamily)
            try {
                $client.Connect($probeAddress, 5173)
                $serverReady = $true
                break
            }
            catch [System.Net.Sockets.SocketException] {
            }
            finally {
                $client.Dispose()
            }
        }

        if ($serverReady) {
            break
        }

        Start-Sleep -Milliseconds 250
    }

    if (-not $serverReady) {
        throw 'Vite did not become ready at http://localhost:5173/ within 20 seconds.'
    }

    Write-Host 'Vite development server is ready at http://localhost:5173/'
    Write-Host 'Starting Sertach UI in development mode. Exit the app to stop the server.'

    & $dotnet run --project $projectFile --configuration Debug -- --dev
    if ($LASTEXITCODE -ne 0) {
        throw "Sertach UI development process exited with code $LASTEXITCODE."
    }
}
finally {
    if ($startedVite -and $null -ne $viteProcess) {
        $viteProcess.Refresh()
        if (-not $viteProcess.HasExited) {
            Stop-Process -Id $viteProcess.Id
        }
    }
}
