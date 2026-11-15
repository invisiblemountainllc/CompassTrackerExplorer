<#
.SYNOPSIS
    Creates a dated backup of CompassTrackerExplorer source, Git history,
    database, and app settings.

.DESCRIPTION
    Builds a single .zip containing:
      * the project source (bin, obj, and other build output excluded)
      * the .git folder, so commit history survives even without GitHub
      * AppData\LocalState (the SQLite database)
      * AppData\Settings (units and marker color settings)
      * optional CSV files when -CsvFolder is supplied
      * README-BACKUP.txt with restore instructions

    The backup is written to a CompassTrackerExplorer-Backups folder under
    -Destination, with a .sha256 sidecar file. The zip is reopened and
    checked after creation.

    The app must be closed so the database and settings are copied
    consistently. Use -AllowRunningApp only if you accept that risk.

.PARAMETER Destination
    Folder that receives the backup, normally the root of a flash drive.
    Defaults to D:\.

.PARAMETER PackageDataPath
    The app's package data folder. Detected automatically from
    %LOCALAPPDATA%\Packages when omitted.

.PARAMETER CsvFolder
    Optional folder of original radiosonde CSV files to include.

.PARAMETER SkipData
    Back up only source and Git history, not the database or settings.

.PARAMETER AllowRunningApp
    Permit a backup while CompassTrackerExplorer.exe is running. The copied
    database may be inconsistent.

.PARAMETER NoGitHistory
    Leave the .git folder out of the backup.

.EXAMPLE
    .\Backup.ps1

.EXAMPLE
    .\Backup.ps1 -Destination E:\ -CsvFolder C:\Users\me\Downloads\radiosonde-csv
#>
[CmdletBinding()]
param(
    [string]$Destination = 'D:\',
    [string]$PackageDataPath,
    [string]$CsvFolder,
    [switch]$SkipData,
    [switch]$AllowRunningApp,
    [switch]$NoGitHistory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectFile = Join-Path $repoRoot 'CompassTrackerExplorer.csproj'
$appProcessName = 'CompassTrackerExplorer'
$packageNamePrefix = 'D45E7722-BF5F-41CE-904B-E8A501CC3BF4_'

function Write-Step([string]$Message) {
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Copy-FolderFiles {
    param(
        [Parameter(Mandatory)][string]$From,
        [Parameter(Mandatory)][string]$To
    )

    if (-not (Test-Path -LiteralPath $From)) {
        return 0
    }

    New-Item -ItemType Directory -Force -Path $To | Out-Null
    $files = @(Get-ChildItem -LiteralPath $From -File -Force)
    foreach ($file in $files) {
        Copy-Item -LiteralPath $file.FullName -Destination $To -Force
    }

    return $files.Count
}

if (-not (Test-Path -LiteralPath $projectFile)) {
    throw "Run this script from the CompassTrackerExplorer repository; '$projectFile' was not found."
}

if (-not (Test-Path -LiteralPath $Destination)) {
    throw "Backup destination '$Destination' does not exist. Insert the flash drive or pass -Destination."
}

$destinationRoot = [System.IO.Path]::GetFullPath($Destination)
$backupFolder = Join-Path $destinationRoot 'CompassTrackerExplorer-Backups'
New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null

try {
    $probe = Join-Path $backupFolder ".write-test-$([Guid]::NewGuid().ToString('N'))"
    Set-Content -LiteralPath $probe -Value 'test' -Encoding Ascii
    Remove-Item -LiteralPath $probe -Force
}
catch {
    throw "Cannot write to '$backupFolder'. Check that the drive is writable and not full."
}

$running = Get-Process -Name $appProcessName -ErrorAction SilentlyContinue
if ($running -and -not $AllowRunningApp) {
    throw "CompassTrackerExplorer is running. Close it first so the database is copied safely, or pass -AllowRunningApp."
}
if ($running) {
    Write-Warning 'CompassTrackerExplorer is running; the copied database may be inconsistent.'
}

$resolvedPackagePath = $null
$dataIncluded = $false
if (-not $SkipData) {
    Write-Step 'Locating app data'

    if ([string]::IsNullOrWhiteSpace($PackageDataPath)) {
        $candidates = @(
            Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Force -ErrorAction SilentlyContinue |
                Where-Object { $_.Name.StartsWith($packageNamePrefix, [StringComparison]::OrdinalIgnoreCase) }
        )

        if ($candidates.Count -eq 0) {
            throw "No app data folder found for package '$packageNamePrefix*'. Run the app once, or pass -PackageDataPath, or use -SkipData."
        }

        $resolvedPackagePath = ($candidates | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
    }
    else {
        if (-not (Test-Path -LiteralPath $PackageDataPath)) {
            throw "Package data path '$PackageDataPath' does not exist."
        }
        $resolvedPackagePath = (Resolve-Path -LiteralPath $PackageDataPath).Path
    }

    $localState = Join-Path $resolvedPackagePath 'LocalState'
    $databaseFile = Join-Path $localState 'compasstracker.db'
    if (-not (Test-Path -LiteralPath $databaseFile)) {
        throw "Database '$databaseFile' was not found. Use -SkipData to back up source only."
    }

    $dataIncluded = $true
}

$stage = Join-Path $env:TEMP "cte-backup-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force -Path $stage | Out-Null

try {
    Write-Step 'Copying project source'
    $excludeDirs = @('bin', 'obj', '.vs', 'AppPackages', 'artifacts', 'TestResults', 'publish')
    if ($NoGitHistory) {
        $excludeDirs += '.git'
    }
    $excludeFiles = @('*.msix', '*.msixupload', '*.appx', '*.appxupload', '*.binlog')

    $robocopyArgs = @(
        $repoRoot,
        $stage,
        '/E',
        '/XD'
    ) + $excludeDirs + @(
        '/XF'
    ) + $excludeFiles + @(
        '/NFL', '/NDL', '/NJH', '/NJS', '/NP',
        '/R:1', '/W:1'
    )

    & robocopy @robocopyArgs | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed with exit code $LASTEXITCODE."
    }

    if ($dataIncluded) {
        Write-Step 'Copying database and settings'
        $dataStage = Join-Path $stage 'AppData'
        $localStateCount = Copy-FolderFiles -From (Join-Path $resolvedPackagePath 'LocalState') -To (Join-Path $dataStage 'LocalState')
        $settingsCount = Copy-FolderFiles -From (Join-Path $resolvedPackagePath 'Settings') -To (Join-Path $dataStage 'Settings')
        Write-Host "    LocalState files: $localStateCount, Settings files: $settingsCount"

        if (-not (Test-Path -LiteralPath (Join-Path $dataStage 'LocalState\compasstracker.db'))) {
            throw 'The database was not copied into the backup staging folder.'
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($CsvFolder)) {
        if (-not (Test-Path -LiteralPath $CsvFolder)) {
            throw "CSV folder '$CsvFolder' does not exist."
        }

        Write-Step 'Copying CSV files'
        $csvStage = Join-Path $stage 'SourceCsv'
        New-Item -ItemType Directory -Force -Path $csvStage | Out-Null
        $csvFiles = @(Get-ChildItem -LiteralPath $CsvFolder -Filter '*.csv' -File -Recurse)
        if ($csvFiles.Count -eq 0) {
            Write-Warning "No .csv files found under '$CsvFolder'."
        }
        foreach ($csv in $csvFiles) {
            $relative = [System.IO.Path]::GetRelativePath($CsvFolder, $csv.FullName)
            $target = Join-Path $csvStage $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            Copy-Item -LiteralPath $csv.FullName -Destination $target -Force
        }
        Write-Host "    CSV files: $($csvFiles.Count)"
    }

    $branch = 'unknown'
    $commit = 'unknown'
    $dirty = $false
    if (Test-Path -LiteralPath (Join-Path $repoRoot '.git')) {
        $branch = (& git -C $repoRoot rev-parse --abbrev-ref HEAD 2>$null)
        $commit = (& git -C $repoRoot rev-parse --short HEAD 2>$null)
        $dirty = [bool](& git -C $repoRoot status --porcelain 2>$null)
    }

    $packageFamily = if ($resolvedPackagePath) { Split-Path -Leaf $resolvedPackagePath } else { 'not included' }
    $created = Get-Date
    $timestamp = $created.ToString('yyyyMMdd-HHmmss')
    $zipName = "CompassTrackerExplorer-backup-$timestamp.zip"
    $zipPath = Join-Path $backupFolder $zipName
    if (Test-Path -LiteralPath $zipPath) {
        throw "Backup '$zipPath' already exists. Try again in a second."
    }

    $readmeTemplate = @'
CompassTrackerExplorer backup
=============================

Created:        {{CREATED}}
Source folder:  {{SOURCE}}
Git branch:     {{BRANCH}}
Git commit:     {{COMMIT}}
Uncommitted:    {{DIRTY}}
Package data:   {{PACKAGE}}
Database:       {{DATABASE}}

Contents
--------
  *.xaml, *.cs, *.csproj, Assets, Services, ...   app source
  .git                                            full Git history (unless built with -NoGitHistory)
  AppData\LocalState                              SQLite database and local app files
  AppData\Settings                                units, marker color, app preferences
  SourceCsv                                       original CSV files, if -CsvFolder was used
  README-BACKUP.txt                               this file

Restore
-------
1. Extract this zip to a folder on the new PC.
2. Install the toolchain: .NET SDK 8+ (this project currently targets .NET 11),
   WinApp CLI 0.7+, and enable Windows Developer Mode.
   See AGENTS.md or https://github.com/microsoft/WinAppCli
3. From the extracted folder, build:
       dotnet build .\CompassTrackerExplorer.csproj -p:Platform=x64
4. Restore data after the app has been registered/run once with the same
   package identity, and with the app closed:
       AppData\LocalState\*  ->  %LOCALAPPDATA%\Packages\{{PACKAGE}}\LocalState\
       AppData\Settings\*    ->  %LOCALAPPDATA%\Packages\{{PACKAGE}}\Settings\
   If the package family name differs on the new PC, use that folder name
   instead. Create the folders if they do not exist.
5. If the GitHub remote is gone, re-add it and push:
       git remote add origin <new-repository-url>
       git push -u origin main

Verify later with the .sha256 file:
       Get-FileHash .\{{ZIPNAME}} -Algorithm SHA256
'@

    $readme = $readmeTemplate.
        Replace('{{CREATED}}', $created.ToString('yyyy-MM-dd HH:mm:ss zzz')).
        Replace('{{SOURCE}}', $repoRoot).
        Replace('{{BRANCH}}', $branch).
        Replace('{{COMMIT}}', $commit).
        Replace('{{DIRTY}}', $(if ($dirty) { 'yes (working tree changes are included)' } else { 'no' })).
        Replace('{{PACKAGE}}', $packageFamily).
        Replace('{{DATABASE}}', $(if ($dataIncluded) { 'included in AppData\LocalState' } else { 'not included (-SkipData)' })).
        Replace('{{ZIPNAME}}', $zipName)

    Set-Content -LiteralPath (Join-Path $stage 'README-BACKUP.txt') -Value $readme -Encoding utf8

    Write-Step 'Compressing backup'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stage,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    Write-Step 'Verifying archive'
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        # ZipDirectory entries use '\' on Windows; normalize to '/' for comparisons.
        $entryNames = @($archive.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
    }
    finally {
        $archive.Dispose()
    }

    $requiredEntries = @('CompassTrackerExplorer.csproj', 'README-BACKUP.txt')
    if ($dataIncluded) {
        $requiredEntries += 'AppData/LocalState/compasstracker.db'
    }
    if (-not $NoGitHistory) {
        $requiredEntries += '.git/HEAD'
    }
    foreach ($required in $requiredEntries) {
        if ($entryNames -notcontains $required) {
            throw "Backup verification failed: '$required' is missing from the zip."
        }
    }
    if ($entryNames | Where-Object { $_ -match '^(bin|obj)/' }) {
        throw 'Backup verification failed: build output was included.'
    }

    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    Set-Content -LiteralPath "$zipPath.sha256" -Value "$hash  $zipName" -Encoding Ascii

    $sizeMb = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
    Write-Host ''
    Write-Host 'Backup complete.' -ForegroundColor Green
    Write-Host "  File:    $zipPath"
    Write-Host "  Size:    $sizeMb MB"
    Write-Host "  Entries: $($entryNames.Count)"
    Write-Host "  SHA256:  $hash"
    Write-Host "  Data:    $(if ($dataIncluded) { 'database + settings included' } else { 'source only' })"
    Write-Host ''
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
