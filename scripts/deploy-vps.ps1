<#
.SYNOPSIS
    Deploys AI Arena to a VPS prepared by deploy/setup-vps.sh: sends the source code over
    SSH, builds the Docker image on the VPS and restarts the services.

.DESCRIPTION
    Needs SSH access to the VPS (key authentication recommended). Secrets are not sent:
    deploy/.env lives on the VPS only, created once from deploy/.env.example.
    The PostgreSQL data, the backups and the certificates are kept between deployments.

.EXAMPLE
    ./scripts/deploy-vps.ps1 -Server root@203.0.113.10
#>
param(
    [Parameter(Mandatory)] [string] $Server,
    [string] $AppDir = '/opt/ai-arena'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$archive = Join-Path ([IO.Path]::GetTempPath()) "ai-arena-$([guid]::NewGuid().ToString('n')).tar.gz"
$remoteScript = [IO.Path]::ChangeExtension($archive, '.sh').Replace('.tar.sh', '.sh')

# Windows OpenSSH is not always on PATH; Git for Windows ships its own client.
function Find-Tool([string] $name) {
    $command = Get-Command $name -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $git = Get-Command git -ErrorAction SilentlyContinue
    if ($git) {
        $candidate = Join-Path (Split-Path (Split-Path $git.Source)) "usr\bin\$name.exe"
        if (Test-Path $candidate) { return $candidate }
    }
    throw "$name not found: install the OpenSSH client or Git for Windows."
}
$ssh = Find-Tool ssh
$scp = Find-Tool scp
# Keep-alive packets: some networks drop an SSH connection that stays silent during the build.
$keepAlive = '-o ServerAliveInterval=20 -o ServerAliveCountMax=6'

# Runs ssh or scp with its output in files, then shows it. Git's ssh hangs when its output
# goes into a PowerShell pipeline (as when this script's own output is piped or captured).
function Invoke-Remote([string] $tool, [string] $arguments) {
    $out = [IO.Path]::GetTempFileName()
    $err = [IO.Path]::GetTempFileName()
    try {
        $process = Start-Process $tool -ArgumentList $arguments -NoNewWindow -Wait -PassThru `
            -RedirectStandardOutput $out -RedirectStandardError $err -RedirectStandardInput ([IO.Path]::GetTempFileName())
        Get-Content $out, $err | ForEach-Object { Write-Host $_ }
        if ($process.ExitCode -ne 0) { throw "$([IO.Path]::GetFileName($tool)) failed ($($process.ExitCode))." }
    }
    finally { Remove-Item $out, $err -ErrorAction SilentlyContinue }
}

function Invoke-Checked([scriptblock] $command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE): $command" }
}

try {
    Write-Host 'Packing the source code...'
    Push-Location $root
    # The commit deployed, read by the server: reports tell what each deployment changed.
    $versionFile = Join-Path $root 'src/AiArena.Server/version.json'
    $commit = git log -1 --format='%h%x1f%s%x1f%cI' 2>$null
    if ($LASTEXITCODE -eq 0 -and $commit) {
        $id, $subject, $date = $commit -split [char]0x1f
        $dirty = git status --porcelain 2>$null
        if ($dirty) { $id = "$id+" }
        [IO.File]::WriteAllText($versionFile, (@{ id = $id; subject = $subject; committedAt = $date } | ConvertTo-Json -Compress))
    }
    try {
        Invoke-Checked {
            tar -czf $archive --exclude=bin --exclude=obj --exclude=node_modules --exclude=.vs --exclude=.claude `
                --exclude=src/AiArena.Server/wwwroot --exclude=replays --exclude=publish --exclude=backups `
                --exclude=deploy/.env --exclude='*.db' --exclude='*.db-*' `
                Dockerfile .dockerignore AiArena.sln Directory.Build.props src web deploy
        }
    }
    finally {
        Remove-Item $versionFile -ErrorAction SilentlyContinue
        Pop-Location
    }


    # Old source folders are replaced so that deleted files do not linger; deploy/.env,
    # backups/ and the Docker volumes are not touched.
    $remote = @"
set -euo pipefail
mkdir -p $AppDir
cd $AppDir
rm -rf src web Dockerfile .dockerignore AiArena.sln Directory.Build.props
tar -xzf /tmp/ai-arena.tar.gz
rm /tmp/ai-arena.tar.gz
if [ ! -f deploy/.env ]; then
  echo 'deploy/.env is missing: create it from deploy/.env.example, then run this script again.' >&2
  exit 2
fi
chmod 600 deploy/.env
docker compose -f deploy/docker-compose.prod.yml up -d --build --remove-orphans
docker image prune -f > /dev/null
for i in `$(seq 1 30); do
  if curl -fsS --max-time 10 http://127.0.0.1:8080/health && curl -fsS --max-time 10 http://127.0.0.1:8082/health; then
    # The streamer's browser kept its connection's address: once prd is recreated, that
    # address may belong to uat. A restart makes it look app-prd up again.
    docker compose -f deploy/docker-compose.prod.yml restart streamer > /dev/null
    echo; exit 0
  fi
  sleep 5
done
echo 'A server does not answer /health: docker compose -f deploy/docker-compose.prod.yml logs app-prd app-uat' >&2
exit 1
"@
    Write-Host "Sending to ${Server}..."
    # The remote script goes as a file, run by name: ssh needs no input from PowerShell.
    [IO.File]::WriteAllText($remoteScript, $remote.Replace("`r`n", "`n"))
    # Relative paths: some scp builds read "C:\..." as a host named C.
    Push-Location (Split-Path $archive)
    try {
        Invoke-Remote $scp "$keepAlive $(Split-Path $archive -Leaf) ${Server}:/tmp/ai-arena.tar.gz"
        Invoke-Remote $scp "$keepAlive $(Split-Path $remoteScript -Leaf) ${Server}:/tmp/ai-arena-deploy.sh"
    }
    finally { Pop-Location }

    Write-Host 'Building and starting on the VPS (a few minutes the first time)...'
    # The full build log stays on the VPS (/tmp/ai-arena-deploy.log); its end is shown here.
    Invoke-Remote $ssh "-n $keepAlive $Server ""bash /tmp/ai-arena-deploy.sh > /tmp/ai-arena-deploy.log 2>&1; status=`$?; rm -f /tmp/ai-arena-deploy.sh; tail -n 15 /tmp/ai-arena-deploy.log; exit `$status"""
    Write-Host 'Deployed.'
}
finally {
    Remove-Item $archive, $remoteScript -ErrorAction SilentlyContinue
}
