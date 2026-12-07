[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BonsaiExe,
    [Parameter(Mandatory)][string]$Workflow
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    throw 'Run this helper in Windows PowerShell (powershell.exe) for the Bonsai 2.9 desktop runtime.'
}

$executable = (Resolve-Path -LiteralPath $BonsaiExe).Path
$workflowPath = (Resolve-Path -LiteralPath $Workflow).Path
$configurationPath = Join-Path (Split-Path -Parent $executable) 'Bonsai.config'
if (-not (Test-Path -LiteralPath $configurationPath -PathType Leaf)) {
    throw "Initialize the selected Bonsai environment first. Missing $configurationPath."
}

$bootstrapper = [Reflection.Assembly]::LoadFrom($executable)
$configurationHelper = $bootstrapper.GetType('Bonsai.Configuration.ConfigurationHelper', $true)
$configuration = $configurationHelper::Load($configurationPath)
$configurationHelper::SetAssemblyResolve($configuration, $true)
$core = [Reflection.Assembly]::Load('Bonsai.Core')
$workflowBuilder = $core.GetType('Bonsai.WorkflowBuilder', $true)
$graphExtensions = $core.GetType('Bonsai.Expressions.ExpressionBuilderGraphExtensions', $true)

$savedDirectory = [Environment]::CurrentDirectory
try {
    [Environment]::CurrentDirectory = Split-Path -Parent $workflowPath
    $reader = [Xml.XmlReader]::Create($workflowPath)
    try { $definition = $workflowBuilder::Serializer.Deserialize($reader) }
    finally { $reader.Dispose() }

    $expression = $graphExtensions::Build($definition.Workflow)
    [pscustomobject]@{
        Workflow = $workflowPath
        Configuration = $configurationPath
        OutputType = $expression.Type.ToString()
    }
}
finally {
    [Environment]::CurrentDirectory = $savedDirectory
}
