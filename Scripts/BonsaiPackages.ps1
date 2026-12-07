$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::InputEncoding = [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)

function Get-BonsaiNativeType([string]$name) {
    return $script:bonsaiAssembly.GetType($name, $true)
}

function Get-BonsaiNuGetResource($repository, [string]$resourceType) {
    $method = $repository.GetType().GetMethod('GetResource', [Type[]]@())
    return $method.MakeGenericMethod((Get-BonsaiNativeType $resourceType)).Invoke($repository, $null)
}

function Search-BonsaiSources($sources, [string]$query, [bool]$includePrerelease, [int]$limit, [string]$packageType) {
    if (-not $sources.Count) {
        throw 'No enabled package sources. Configure one in this Bonsai environment or open its native Package Manager.'
    }

    $filter = (Get-BonsaiNativeType 'Bonsai.NuGet.QueryHelper')::CreateSearchFilter($includePrerelease, $packageType)
    $found = @()
    $warnings = @()
    foreach ($repository in $sources) {
        $name = $repository.PackageSource.Name
        try {
            $resource = Get-BonsaiNuGetResource $repository 'NuGet.Protocol.Core.Types.PackageSearchResource'
            if ($null -eq $resource) { throw 'The feed does not support package search.' }
            $matches = $resource.SearchAsync($query, $filter, 0, $limit, $nativeLogger, $nativeCancellation).GetAwaiter().GetResult()
            $found += @($matches | ForEach-Object {
                $licenseUrl = $null
                if ($_.LicenseUrl) { $licenseUrl = $_.LicenseUrl.AbsoluteUri }
                [pscustomobject]@{
                    id = $_.Identity.Id
                    version = $_.Identity.Version.ToNormalizedString()
                    source = $name
                    description = $_.Description
                    requiresLicenseAcceptance = $_.RequireLicenseAcceptance
                    licenseUrl = $licenseUrl
                }
            })
        }
        catch { $warnings += "${name}: $($_.Exception.GetBaseException().Message)" }
    }
    if ($warnings.Count -eq $sources.Count) { throw ($warnings -join ' | ') }
    return @{
        sources = @($sources | ForEach-Object { $_.PackageSource.Name })
        packages = @($found | Select-Object -First $limit)
        warnings = $warnings
    }
}

function Enable-PackageLicenseAcceptance($manager) {
    # Compile a .NET delegate because NuGet can raise the event on a worker thread.
    $expression = [Linq.Expressions.Expression]
    $event = $manager.GetType().GetEvent('RequiringLicenseAcceptance')
    $argsType = Get-BonsaiNativeType 'Bonsai.NuGet.RequiringLicenseAcceptanceEventArgs'
    $sender = $expression::Parameter([object], 'sender')
    $eventArgs = $expression::Parameter($argsType, 'args')
    $setter = $argsType.GetProperty('LicenseAccepted').GetSetMethod()
    $assign = $expression::Call($eventArgs, $setter, [Linq.Expressions.Expression[]]@($expression::Constant($true)))
    $delegate = $expression::Lambda($event.EventHandlerType, $assign,
        [Linq.Expressions.ParameterExpression[]]@($sender, $eventArgs)).Compile()
    $event.AddEventHandler($manager, $delegate)
}

function Assert-PackageVersionAvailable([string]$id, $version, $sources) {
    $cache = [Activator]::CreateInstance((Get-BonsaiNativeType 'NuGet.Protocol.Core.Types.SourceCacheContext'), $true)
    $warnings = @()
    try {
        foreach ($repository in $sources) {
            try {
                $resource = Get-BonsaiNuGetResource $repository 'NuGet.Protocol.Core.Types.FindPackageByIdResource'
                if ($resource -and $resource.DoesPackageExistAsync($id, $version, $cache,
                        $nativeLogger, $nativeCancellation).GetAwaiter().GetResult()) { return }
            }
            catch { $warnings += $_.Exception.GetBaseException().Message }
        }
    }
    finally { $cache.Dispose() }
    $message = "Exact package version $id $version was not found in the enabled sources."
    if ($warnings.Count) { $message += ' ' + ($warnings -join ' | ') }
    throw $message
}

function Invoke-PackageChange($request, $manager, $framework, [string]$root) {
    $parameters = $request.arguments
    $id = [string]$parameters.packageId
    if ($id -in @('Bonsai', 'Bonsai.Core', 'Bonsai.Editor', 'Bonsai.Design')) {
        throw 'Use the official Bonsai installer or native Package Manager to update the editor and its core packages.'
    }
    $bootstrapperName = [IO.Path]::GetFileNameWithoutExtension($request.executable)
    $running = @(Get-Process -Name $bootstrapperName,Bonsai,Bonsai64 -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) })
    if ($running.Count) { throw 'Close the Bonsai editor and stop workflows using this environment, then retry.' }

    $path = Join-Path $root 'Bonsai.config'
    if (-not [IO.File]::Exists($path)) { throw 'Initialize this Bonsai environment before changing packages.' }
    try { $lock = [IO.File]::Open((Join-Path $root '.bonsai-mcp-packages.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] { throw 'Another MCP package operation is using this Bonsai environment.' }
    try {
        $manifest = (Get-BonsaiNativeType 'Bonsai.Configuration.ConfigurationHelper')::Load($path)
        $entries = @($manager.GetInstalledPackagesAsync($nativeCancellation).GetAwaiter().GetResult() |
            Where-Object { $_.Identity.Id -eq $id })
        $installed = $entries | Sort-Object { $_.Identity.Version } -Descending | Select-Object -First 1
        if ($request.operation -eq 'uninstall' -and -not $installed) {
            return @{ id = $id; status = 'not_installed' }
        }

        if ($request.operation -ne 'uninstall') {
            $version = (Get-BonsaiNativeType 'NuGet.Versioning.NuGetVersion')::Parse([string]$parameters.version)
            if ($installed -and $installed.Identity.Version.CompareTo($version) -eq 0) {
                return @{ id = $id; version = $version.ToNormalizedString(); status = 'already_installed' }
            }
            if ($request.operation -eq 'install' -and $installed) {
                throw "$id version $($installed.Identity.Version) is already installed. Use update_bonsai_package."
            }
            if ($request.operation -eq 'update' -and (-not $installed -or $installed.Identity.Version.CompareTo($version) -gt 0)) {
                throw 'An update requires an installed package and a newer version.'
            }
            Assert-PackageVersionAvailable $id $version $sources
        }

        $updater = (Get-BonsaiNativeType 'Bonsai.Configuration.PackageConfigurationUpdater')::new(
            $framework, $manifest, $manager, $request.executable, $null)
        try {
            if ($request.operation -eq 'uninstall') {
                if (-not $manager.UninstallPackageAsync($installed.Identity, $framework, $false, $nativeCancellation).GetAwaiter().GetResult()) {
                    throw "Bonsai could not uninstall $id."
                }
                if (@($manager.GetInstalledPackagesAsync($nativeCancellation).GetAwaiter().GetResult() |
                        Where-Object { $_.Identity.Equals($installed.Identity) }).Count) {
                    throw "Bonsai kept $id installed. It may be required by another package."
                }
                return @{ id = $id; version = $installed.Identity.Version.ToNormalizedString(); status = 'uninstalled' }
            }

            if ($parameters.acceptLicense) { Enable-PackageLicenseAcceptance $manager }
            $identity = (Get-BonsaiNativeType 'NuGet.Packaging.Core.PackageIdentity')::new($id, $version)
            try { $package = $manager.InstallPackageAsync($identity, $framework, $false, $nativeCancellation).GetAwaiter().GetResult() }
            catch {
                $message = $_.Exception.GetBaseException().Message
                if (-not $parameters.acceptLicense -and $message -match 'license|cancel') {
                    throw "$message Review any required package licenses before using acceptLicense=true."
                }
                throw
            }
            if (-not $package) { throw "Bonsai did not install $id." }
            $package.Dispose()
            $saved = (Get-BonsaiNativeType 'Bonsai.Configuration.ConfigurationHelper')::Load($path)
            if (-not ($saved.Packages | Where-Object {
                $_.Id -eq $id -and (Get-BonsaiNativeType 'NuGet.Versioning.NuGetVersion')::Parse($_.Version).Equals($version)
            })) {
                throw "Bonsai did not register $id $version in its environment."
            }
            return @{ id = $id; version = $version.ToNormalizedString(); status = $(if ($installed) { 'updated' } else { 'installed' }) }
        }
        finally { $updater.Dispose() }
    }
    finally { $lock.Dispose() }
}

try {
    $request = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $root = [IO.Path]::GetDirectoryName($request.executable)
    $script:bonsaiAssembly = [Reflection.Assembly]::LoadFrom($request.executable)
    $settings = (Get-BonsaiNativeType 'NuGet.Configuration.Settings')::LoadDefaultSettings($root)
    $provider = (Get-BonsaiNativeType 'NuGet.Configuration.PackageSourceProvider')::new($settings)
    $manager = (Get-BonsaiNativeType 'Bonsai.NuGet.LicenseAwarePackageManager')::new($settings, $provider, (Join-Path $root 'Packages'))
    $framework = (Get-BonsaiNativeType 'NuGet.Frameworks.NuGetFramework')::ParseFolder('net472')
    $nativeLogger = (Get-BonsaiNativeType 'NuGet.Common.NullLogger')::Instance
    $deadline = New-Object Threading.CancellationTokenSource ([TimeSpan]::FromMinutes(3))
    $nativeCancellation = $deadline.Token
    try {
        $sources = @($manager.SourceRepositoryProvider.GetRepositories() | Where-Object { $_.PackageSource.IsEnabled })
        if ($request.arguments.source) {
            $sources = @($sources | Where-Object { $_.PackageSource.Name -eq $request.arguments.source })
            if (-not $sources.Count) { throw "Unknown or disabled package source '$($request.arguments.source)'." }
        }
        if ($request.operation -eq 'list') {
            $manifest = (Get-BonsaiNativeType 'Bonsai.Configuration.ConfigurationHelper')::Load((Join-Path $root 'Bonsai.config'))
            $installed = @($manager.GetInstalledPackagesAsync($nativeCancellation).GetAwaiter().GetResult())
            $result = @{
                environment = $root
                sources = @($sources | ForEach-Object { $_.PackageSource.Name })
                packages = @($manifest.Packages | Sort-Object Id | ForEach-Object {
                    $id = $_.Id
                    $version = (Get-BonsaiNativeType 'NuGet.Versioning.NuGetVersion')::Parse($_.Version)
                    @{
                        id = $id
                        version = $version.ToNormalizedString()
                        installed = [bool]($installed | Where-Object { $_.Identity.Id -eq $id -and $_.Identity.Version.Equals($version) } | Select-Object -First 1)
                    }
                })
            }
        }
        elseif ($request.operation -eq 'search') {
            $result = Search-BonsaiSources $sources $request.arguments.query $request.arguments.includePrerelease $request.arguments.limit 'BonsaiLibrary'
        }
        elseif ($request.operation -in @('install', 'update', 'uninstall')) {
            $result = Invoke-PackageChange $request $manager $framework $root
        }
        elseif ($request.operation.StartsWith('gallery_')) {
            . (Join-Path $PSScriptRoot 'BonsaiGallery.ps1')
            $result = Invoke-BonsaiGalleryOperation $request $settings $sources $framework
        }
        else { throw 'Unknown Bonsai package operation.' }
    }
    finally { $deadline.Dispose() }
    [Console]::Out.WriteLine((@{ result = $result } | ConvertTo-Json -Compress -Depth 12))
}
catch {
    [Console]::Out.WriteLine((@{ error = $_.Exception.GetBaseException().Message } | ConvertTo-Json -Compress))
    exit 1
}
