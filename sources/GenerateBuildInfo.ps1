param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath
)

# Rufzeichen statt des vollen git user.name im Fenstertitel.
$gitUser = "DH1RK"

$gitBranch = (git rev-parse --abbrev-ref HEAD) 2>$null
if (-not $gitBranch) { $gitBranch = "unknown" }

# Kurz-Hash des Commits, "+" = beim Bauen gab es noch nicht committete Aenderungen
$gitCommit = (git rev-parse --short HEAD) 2>$null
if (-not $gitCommit) { $gitCommit = "unknown" }
elseif (git status --porcelain --untracked-files=no) { $gitCommit = "$gitCommit+" }

$compileTime = Get-Date -Format "yyyy-MM-dd"

# Version aus dem Release-Tag (Rxx.yy bzw. Dxx.yy): "R01.00" genau auf dem Tag, "R01.00-3-g1a2b3c4" danach,
# "-dirty" mit nicht committeten Aenderungen, ohne Tag nur der Hash.
$describe = (git describe --tags --match "[RD][0-9][0-9].[0-9][0-9]" --always --dirty) 2>$null
if (-not $describe) { $describe = "unknown" }

$content = @"
[assembly: System.Reflection.AssemblyInformationalVersion("$describe")]

namespace DH1RK
{
    internal static class BuildInfo
    {
        public const string GitUser = "$gitUser";
        public const string GitBranch = "$gitBranch";
        public const string GitCommit = "$gitCommit";
        public const string CompileTime = "$compileTime";
    }
}
"@

Set-Content -Path $OutputPath -Value $content -Encoding UTF8
