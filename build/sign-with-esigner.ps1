#Requires -Version 5.1
<#
.SYNOPSIS
    Signs one file with SSL.com eSigner, in place: an assembly (Authenticode)
    or a NuGet package (an author signature).

.DESCRIPTION
    The signing key never reaches this machine. CodeSignTool sends a hash of the
    file to SSL.com and gets a signature back from a cloud HSM, which is the
    only reason a release can be signed on a GitHub runner at all.

    Credentials come from the environment: they are not parameters of this
    script and not in a file in the repository. CodeSignTool itself takes them
    on its command line and offers no other way, so this is for a runner that
    serves one job and is then thrown away, not for a shared machine.

    CodeSignTool is a .bat file, so cmd.exe reads its command line. Every
    argument is put in quotes here, which is what makes cmd.exe leave a space
    and the characters & | < > ^ ( ) in a credential alone.

    Nothing here is silent: a release that could not be signed must fail in
    this script, not publish a package nobody can tell from a forgery.

.PARAMETER Path
    The file to sign: a .dll or a .nupkg. It comes back signed at the same path.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Path
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# One line that says what is wrong, not a stack trace with the line buried in it.
function Fail([string] $message) {
    [Console]::Error.WriteLine("sign-with-esigner: $message")
    exit 1
}

# The signature NuGet put in a package, or $null for a package without one.
function PackageSignature([string] $package) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($assembly in 'System.Security', 'System.Security.Cryptography.Pkcs') {
        try { Add-Type -AssemblyName $assembly } catch { }
    }

    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $entry = $zip.GetEntry('.signature.p7s')
        if (-not $entry) { return $null }

        $memory = New-Object IO.MemoryStream
        $stream = $entry.Open()
        try { $stream.CopyTo($memory) } finally { $stream.Dispose() }

        $cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
        $cms.Decode($memory.ToArray())
        return $cms
    }
    finally {
        $zip.Dispose()
    }
}

# The contract with the release workflow, which sets all five. CodeSignTool.bat
# reads CODE_SIGN_TOOL_PATH itself, to find the JRE it ships with.
$required = @(
    'ES_USERNAME'
    'ES_PASSWORD'
    'ES_CREDENTIAL_ID'
    'ES_TOTP_SECRET'
    'CODE_SIGN_TOOL_PATH'
)

$missing = @($required | Where-Object { -not [Environment]::GetEnvironmentVariable($_) })
if ($missing.Count -gt 0) {
    Fail ("cannot sign, not set: {0}. All of {1} must be present; the release workflow sets them from the secrets of the 'release' environment." -f
          ($missing -join ', '), ($required -join ', '))
}

# True when cmd.exe would put something else in the place of a part of the
# value: %NAME% of a variable that is set, or of one cmd.exe makes up itself.
function IsReplacedByCmd([string] $value) {
    $made = @('CD', 'DATE', 'TIME', 'RANDOM', 'ERRORLEVEL', 'CMDEXTVERSION', 'CMDCMDLINE', 'HIGHESTNUMANODENUMBER')
    foreach ($match in [regex]::Matches($value, '%([^%]+)%')) {
        $variable = ($match.Groups[1].Value -split ':')[0]
        if ($made -contains $variable.ToUpperInvariant()) { return $true }
        if ($null -ne [Environment]::GetEnvironmentVariable($variable)) { return $true }
    }
    return $false
}

# One argument of the command line: in quotes, so that cmd.exe reads nothing
# into it. Backslashes at its end are doubled, or they would take the closing
# quote for themselves when the tool reads its arguments.
function Quoted([string] $argument) {
    return '"' + ($argument -replace '(\\+)$', '$1$1') + '"'
}

# In quotes everything arrives as written but these two, and what comes back
# for them is an authentication error that says nothing about why.
foreach ($name in @('ES_USERNAME', 'ES_PASSWORD', 'ES_CREDENTIAL_ID', 'ES_TOTP_SECRET')) {
    $value = [Environment]::GetEnvironmentVariable($name)
    if ($value.Contains('"') -or (IsReplacedByCmd $value)) {
        Fail "$name holds a double quote, or a %NAME% that cmd.exe replaces. Neither reaches CodeSignTool as written. Change the value."
    }
}

if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
    Fail "'$Path' does not exist."
}
$file = (Resolve-Path -LiteralPath $Path).ProviderPath

# CodeSignTool picks how to sign from the extension. Anything else it would
# refuse, or worse, sign as something it is not.
$extension = [IO.Path]::GetExtension($file).ToLowerInvariant()
if ($extension -ne '.dll' -and $extension -ne '.nupkg') {
    Fail "'$file' is neither a .dll nor a .nupkg."
}

$tool = Join-Path $env:CODE_SIGN_TOOL_PATH 'CodeSignTool.bat'
if (-not (Test-Path -LiteralPath $tool -PathType Leaf)) {
    Fail "CodeSignTool.bat is not at '$tool'. CODE_SIGN_TOOL_PATH points at the unzipped tool directory."
}

Write-Host "Signing $file"

# Signed into a directory of its own and then put back, so that the file is
# either the unsigned one or the signed one, never half of each.
$out = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Path $out | Out-Null

try {
    $arguments = @(
        'sign'
        "-username=$($env:ES_USERNAME)"
        "-password=$($env:ES_PASSWORD)"
        "-credential_id=$($env:ES_CREDENTIAL_ID)"
        "-totp_secret=$($env:ES_TOTP_SECRET)"
        "-input_file_path=$file"
        "-output_dir_path=$out"
    )
    $line = (Quoted $tool) + ' ' + (($arguments | ForEach-Object { Quoted $_ }) -join ' ')

    # Started by hand: PowerShell quotes an argument of its own accord only
    # when it holds a space. /s makes cmd.exe take the line between the outer
    # quotes as it is; the tool writes to this script's own output.
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $env:ComSpec
    $start.Arguments = '/d /s /c "' + $line + '"'
    $start.UseShellExecute = $false

    $process = [System.Diagnostics.Process]::Start($start)
    $process.WaitForExit()
    $exit = $process.ExitCode
    $process.Dispose()

    if ($exit -ne 0) {
        Fail "CodeSignTool exited $exit signing '$file'."
    }

    $signed = Join-Path $out ([IO.Path]::GetFileName($file))
    if (-not (Test-Path -LiteralPath $signed -PathType Leaf)) {
        Fail "CodeSignTool reported success but wrote no '$([IO.Path]::GetFileName($file))' to its output directory."
    }

    Copy-Item -LiteralPath $signed -Destination $file -Force
}
finally {
    Remove-Item -LiteralPath $out -Recurse -Force -ErrorAction SilentlyContinue
}

# CodeSignTool has been known to report success for a file it did not sign, so
# its exit code is not the answer to "is it signed". Ask the file.
if ($extension -eq '.dll') {
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid') {
        Fail ("'{0}' is not validly signed after signing: status {1} ({2})." -f
              $file, $signature.Status, $signature.StatusMessage)
    }

    Write-Host ("  signed by {0}" -f $signature.SignerCertificate.Subject)
    if (-not $signature.TimeStamperCertificate) {
        # Without a timestamp the signature stops verifying the day the certificate expires.
        Fail "'$file' was signed without a timestamp. Check TSA_URL in CodeSignTool's conf/code_sign_tool.properties."
    }
    Write-Host ("  timestamped by {0}" -f $signature.TimeStamperCertificate.Subject)
}
else {
    $cms = PackageSignature $file
    if (-not $cms -or $cms.SignerInfos.Count -eq 0) {
        Fail "'$file' holds no signature after signing."
    }

    $signer = $cms.SignerInfos[0]
    Write-Host ("  signed by {0}" -f $signer.Certificate.Subject)

    # 1.2.840.113549.1.9.16.2.14 is the RFC 3161 timestamp, which nuget.org requires.
    $stamped = @($signer.UnsignedAttributes | Where-Object { $_.Oid.Value -eq '1.2.840.113549.1.9.16.2.14' })
    if ($stamped.Count -eq 0) {
        Fail "'$file' was signed without a timestamp. Check TSA_LEGACY_URL in CodeSignTool's conf/code_sign_tool.properties."
    }
    Write-Host "  timestamped"
}

# Said out loud: the caller reads $LASTEXITCODE, and nothing above sets it when
# all went well, since the tool is not started the way PowerShell starts one.
exit 0
