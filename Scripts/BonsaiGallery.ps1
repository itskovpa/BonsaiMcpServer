function ConvertTo-GalleryRelativePath([string]$value, [bool]$allowContentPrefix = $true) {
    if ([string]::IsNullOrWhiteSpace($value)) { throw 'The Gallery package contains an empty content path.' }
    $normalized = $value.Replace('\', '/')
    if ($normalized.StartsWith('/') -or $normalized -match '\A[A-Za-z]:' -or $normalized.Contains(':')) {
        throw "The Gallery package contains a rooted or invalid content path: $value"
    }
    if ($allowContentPrefix -and $normalized.StartsWith('content/', [StringComparison]::OrdinalIgnoreCase)) {
        $normalized = $normalized.Substring(8)
    }

    $segments = $normalized.Split('/')
    $unsafeSegments = @($segments | Where-Object {
        $_ -in @('', '.', '..') -or $_.EndsWith('.') -or $_.EndsWith(' ')
    })
    if (-not $segments.Count -or $unsafeSegments.Count -gt 0) {
        throw "The Gallery package contains an unsafe content path: $value"
    }
    foreach ($segment in $segments) {
        if ($segment.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or
            $segment -match '\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?\z') {
            throw "The Gallery package contains an invalid Windows path component: $segment"
        }
    }
    return [string]::Join([string][IO.Path]::DirectorySeparatorChar, $segments)
}

function Get-GalleryNearestContentGroup($reader, $framework) {
    $groups = @($reader.GetContentItems())
    if (-not $groups.Count) { throw 'The Gallery package has no workflow content for Bonsai.' }

    $frameworkType = Get-BonsaiNativeType 'NuGet.Frameworks.NuGetFramework'
    $reducerType = Get-BonsaiNativeType 'NuGet.Frameworks.FrameworkReducer'
    $reducer = [Activator]::CreateInstance($reducerType, $true)
    try {
        $listType = [Collections.Generic.List``1].MakeGenericType($frameworkType)
        $frameworks = [Activator]::CreateInstance($listType)
        foreach ($group in $groups) { [void]$frameworks.Add($group.TargetFramework) }
        $flags = [Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic
        $method = $reducerType.GetMethods($flags) | Where-Object {
            $_.Name -eq 'GetNearest' -and $_.GetParameters().Count -eq 2 -and
            $_.GetParameters()[0].ParameterType -eq $frameworkType
        } | Select-Object -First 1
        if (-not $method) { throw 'The Bonsai package framework resolver is unavailable.' }
        $nearest = $method.Invoke($reducer.PSObject.BaseObject,
            [object[]]@($framework.PSObject.BaseObject, $frameworks.PSObject.BaseObject))
        if ($null -eq $nearest) { throw 'The Gallery package does not contain content compatible with Bonsai net472.' }
        $group = $groups | Where-Object { $_.TargetFramework.Equals($nearest) } | Select-Object -First 1
        if (-not $group) { throw 'The Gallery package content group could not be selected.' }
        return $group
    }
    finally { if ($reducer -is [IDisposable]) { $reducer.Dispose() } }
}

function Get-GalleryEntryPoint($reader, [string]$packageId, [string]$packagePath) {
    $metadataFiles = @($reader.GetFiles() | Where-Object {
        $_.Replace('\', '/') -ceq 'bonsai.json'
    })
    if ($metadataFiles.Count -gt 1) { throw 'The Gallery package has multiple bonsai.json metadata files.' }
    if ($metadataFiles.Count -eq 1) {
        $stream = $reader.GetStream($metadataFiles[0])
        try {
            $textReader = New-Object IO.StreamReader($stream)
            try { $metadata = $textReader.ReadToEnd() | ConvertFrom-Json }
            finally { $textReader.Dispose() }
        }
        finally { $stream.Dispose() }
        $galleryProperty = $metadata.PSObject.Properties['gallery']
        if (-not $galleryProperty) { $galleryProperty = $metadata.PSObject.Properties['Gallery'] }
        $main = if ($galleryProperty) { $galleryProperty.Value.PSObject.Properties['$main'] }
        if ($main -and $main.Value.path) {
            return ConvertTo-GalleryRelativePath ([string]$main.Value.path)
        }
    }

    return ConvertTo-GalleryRelativePath ($packageId + '.bonsai')
}

function Assert-GalleryDestination([string]$workspacePath, [string]$destinationPath, [string]$folderName) {
    if ([string]::IsNullOrWhiteSpace($workspacePath) -or [string]::IsNullOrWhiteSpace($destinationPath)) {
        throw 'A configured workspace and a new destination folder are required.'
    }
    $workspace = [IO.Path]::GetFullPath($workspacePath)
    $root = [IO.Path]::GetPathRoot($workspace)
    while ($workspace.Length -gt $root.Length -and ($workspace.EndsWith('\') -or $workspace.EndsWith('/'))) {
        $workspace = $workspace.Substring(0, $workspace.Length - 1)
    }
    $destination = [IO.Path]::GetFullPath($destinationPath)
    if (-not [string]::Equals([IO.Path]::GetDirectoryName($destination), $workspace, [StringComparison]::OrdinalIgnoreCase) -or
        -not [string]::Equals([IO.Path]::GetFileName($destination), $folderName, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Gallery imports must be a new direct child folder of the configured workspace.'
    }
    if (-not [IO.Directory]::Exists($workspace)) { throw "Configured workspace folder does not exist: $workspace" }
    if ([IO.Directory]::Exists($destination) -or [IO.File]::Exists($destination)) {
        throw "The workspace folder already exists: $destination"
    }
    return @{ workspace = $workspace; destination = $destination }
}

function Assert-GalleryNoReparsePoints([string]$root) {
    $attributes = [IO.File]::GetAttributes($root)
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'The Gallery staging folder contains a reparse point and cannot be safely committed.'
    }
    $pendingDirectories = New-Object System.Collections.Stack
    $pendingDirectories.Push($root)
    while ($pendingDirectories.Count -gt 0) {
        $directory = $pendingDirectories.Pop()
        foreach ($item in [IO.Directory]::EnumerateFileSystemEntries($directory)) {
            $attributes = [IO.File]::GetAttributes($item)
            if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'The Gallery staging folder contains a reparse point and cannot be safely committed.'
            }
            if (($attributes -band [IO.FileAttributes]::Directory) -ne 0) {
                $pendingDirectories.Push($item)
            }
        }
    }
}

function Write-GalleryPackageContent($reader, $contentGroup, [string]$entryPoint, [string]$folderName,
    [bool]$hasMetadata, [string]$stagePath) {
    $copiedEntryPoint = $false
    $copiedFiles = @()
    foreach ($packagePath in @($contentGroup.Items)) {
        $relative = ConvertTo-GalleryRelativePath ([string]$packagePath)
        $effectiveRelative = $relative
        if ([string]::Equals($relative, $entryPoint, [StringComparison]::OrdinalIgnoreCase)) {
            $effectiveRelative = $folderName + '.bonsai'
            $copiedEntryPoint = $true
        }
        elseif (-not $hasMetadata -and [string]::Equals($relative, ($entryPoint + '.layout'), [StringComparison]::OrdinalIgnoreCase)) {
            $effectiveRelative = $folderName + '.bonsai.layout'
        }

        $targetPath = [IO.Path]::GetFullPath([IO.Path]::Combine($stagePath, $effectiveRelative))
        $stagePrefix = [IO.Path]::GetFullPath($stagePath) + [IO.Path]::DirectorySeparatorChar
        if (-not $targetPath.StartsWith($stagePrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Gallery content path escaped the staging folder: $packagePath"
        }

        $current = $stagePath
        $segments = $effectiveRelative.Split([IO.Path]::DirectorySeparatorChar)
        for ($i = 0; $i -lt ($segments.Count - 1); $i++) {
            $segment = $segments[$i]
            $current = [IO.Path]::Combine($current, $segment)
            if (-not [IO.Directory]::Exists($current)) { [void][IO.Directory]::CreateDirectory($current) }
            if ([IO.Directory]::Exists($current) -and
                (([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) -ne 0)) {
                throw 'Gallery content encountered a reparse point in the staging folder.'
            }
            if ([IO.File]::Exists($current)) { throw 'Gallery content conflicts with a file in the staging folder.' }
        }

        $inputStream = $reader.GetStream($packagePath)
        try {
            $output = [IO.File]::Open($targetPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $inputStream.CopyTo($output) }
            finally { $output.Dispose() }
        }
        finally { $inputStream.Dispose() }
        $copiedFiles += $effectiveRelative
    }

    if (-not $copiedEntryPoint -or -not [IO.File]::Exists([IO.Path]::Combine($stagePath, $folderName + '.bonsai'))) {
        throw "The Gallery package has no default workflow entry point '$entryPoint' for Bonsai net472."
    }
    return ,$copiedFiles
}

function Get-GalleryPackageFromSources([string]$packageId, $version, $sources) {
    if (-not $sources.Count) { throw 'No enabled package sources. Configure one in this Bonsai environment.' }
    $cache = [Activator]::CreateInstance((Get-BonsaiNativeType 'NuGet.Protocol.Core.Types.SourceCacheContext'), $true)
    $warnings = @()
    try {
        foreach ($repository in $sources) {
            $stream = New-Object IO.MemoryStream
            $reader = $null
            try {
                $resource = Get-BonsaiNuGetResource $repository 'NuGet.Protocol.Core.Types.FindPackageByIdResource'
                if (-not $resource) { throw 'The package source cannot provide package archives.' }
                $found = $resource.CopyNupkgToStreamAsync($packageId, $version, $stream,
                    $cache, $nativeLogger, $nativeCancellation).GetAwaiter().GetResult()
                if (-not $found) { continue }
                $stream.Position = 0
                $readerType = Get-BonsaiNativeType 'NuGet.Packaging.PackageArchiveReader'
                $flags = [Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic
                $constructor = $readerType.GetConstructors($flags) | Where-Object {
                    $parameters = $_.GetParameters()
                    $parameters.Count -ge 1 -and $parameters[0].ParameterType.IsAssignableFrom([IO.Stream])
                } | Sort-Object { $_.GetParameters().Count } | Select-Object -First 1
                if (-not $constructor) { throw 'The Bonsai package reader is unavailable.' }
                $parameters = $constructor.GetParameters()
                $constructorArguments = New-Object object[] $parameters.Count
                $constructorArguments[0] = $stream.PSObject.BaseObject
                for ($i = 1; $i -lt $parameters.Count; $i++) {
                    if ($parameters[$i].ParameterType -eq [bool]) { $constructorArguments[$i] = ($i -eq 1) }
                    elseif ($parameters[$i].IsOptional) { $constructorArguments[$i] = $parameters[$i].DefaultValue }
                    elseif ($parameters[$i].ParameterType.IsValueType) {
                        $constructorArguments[$i] = [Activator]::CreateInstance($parameters[$i].ParameterType)
                    }
                    else { $constructorArguments[$i] = $null }
                }
                $reader = $constructor.Invoke($constructorArguments)
                $identity = $reader.GetIdentity()
                if (-not [string]::Equals($identity.Id, $packageId, [StringComparison]::OrdinalIgnoreCase) -or
                    $identity.Version.CompareTo($version) -ne 0) {
                    throw 'The package archive identity did not match the requested ID and version.'
                }
                $packageExtensions = Get-BonsaiNativeType 'Bonsai.NuGet.PackageExtensions'
                if (-not $packageExtensions.GetMethod('IsGalleryPackage').Invoke($null,
                        [object[]]@($reader.PSObject.BaseObject))) {
                    throw "$packageId $version is not a Bonsai Gallery package in source '$($repository.PackageSource.Name)'."
                }
                return @{ source = $repository.PackageSource.Name; stream = $stream; reader = $reader }
            }
            catch {
                $warnings += "$($repository.PackageSource.Name): $($_.Exception.GetBaseException().Message)"
                if ($reader) { $reader.Dispose() }
                $stream.Dispose()
            }
        }
    }
    finally { $cache.Dispose() }
    $message = "Exact package version $packageId $($version.ToNormalizedString()) was not found in the enabled sources."
    if ($warnings.Count) { $message += ' ' + ($warnings -join ' | ') }
    throw $message
}

function Import-BonsaiGalleryExample($request, $sources, $framework) {
    $parameters = $request.arguments
    $packageId = [string]$parameters.packageId
    if ($packageId -notmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z') { throw 'Use an exact NuGet package ID.' }
    $version = (Get-BonsaiNativeType 'NuGet.Versioning.NuGetVersion')::Parse([string]$parameters.version)
    $destination = Assert-GalleryDestination ([string]$parameters.workspacePath) ([string]$parameters.destinationPath) ([string]$parameters.folderName)

    $download = Get-GalleryPackageFromSources $packageId $version $sources
    $reader = $download.reader
    $stream = $download.stream
    $stagePath = Join-Path $destination.workspace ('.bonsai-gallery-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        $identity = $reader.GetIdentity()
        if (-not [string]::Equals($identity.Id, $packageId, [StringComparison]::OrdinalIgnoreCase) -or
            $identity.Version.CompareTo($version) -ne 0) {
            throw 'The package archive identity did not match the requested ID and version.'
        }
        $packageExtensions = Get-BonsaiNativeType 'Bonsai.NuGet.PackageExtensions'
        $isGallery = $packageExtensions.GetMethod('IsGalleryPackage').Invoke($null, [object[]]@($reader.PSObject.BaseObject))
        if (-not $isGallery) { throw "$packageId $version is not a Bonsai Gallery package." }

        $entryPoint = Get-GalleryEntryPoint $reader $packageId $null
        $contentGroup = Get-GalleryNearestContentGroup $reader $framework
        $contentPaths = @($contentGroup.Items | ForEach-Object { ConvertTo-GalleryRelativePath ([string]$_) })
        if (-not ($contentPaths | Where-Object { [string]::Equals($_, $entryPoint, [StringComparison]::OrdinalIgnoreCase) })) {
            throw "The Gallery package default workflow '$entryPoint' is not in its Bonsai net472 content."
        }

        $hasMetadata = @($reader.GetFiles() | Where-Object { $_.Replace('\', '/') -ceq 'bonsai.json' }).Count -gt 0
        $dependencies = @($reader.NuspecReader.GetDependencyGroups() | ForEach-Object {
            foreach ($dependency in $_.Packages) {
                @{ id = $dependency.Id; versionRange = $dependency.VersionRange.ToNormalizedString() }
            }
        })
        [void][IO.Directory]::CreateDirectory($stagePath)
        if (([IO.File]::GetAttributes($stagePath) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Could not create a safe Gallery staging folder.'
        }
        $files = Write-GalleryPackageContent $reader $contentGroup $entryPoint ([string]$parameters.folderName) $hasMetadata $stagePath
        Assert-GalleryNoReparsePoints $stagePath
        [IO.Directory]::Move($stagePath, $destination.destination)

        return @{
            id = $identity.Id
            version = $identity.Version.ToNormalizedString()
            source = $download.source
            folder = $destination.destination
            workflow = [IO.Path]::Combine($destination.destination, ([string]$parameters.folderName + '.bonsai'))
            files = @($files)
            dependencies = $dependencies
            dependenciesInstalled = $false
            workflowOpened = $false
        }
    }
    finally {
        if ($reader) { $reader.Dispose() }
        if ($stream) { $stream.Dispose() }
        if ([IO.Directory]::Exists($stagePath)) {
            try {
                Assert-GalleryNoReparsePoints $stagePath
                [IO.Directory]::Delete($stagePath, $true)
            }
            catch { }
        }
    }
}

function Invoke-BonsaiGalleryOperation($request, $settings, $sources, $framework) {
    switch ($request.operation) {
        'gallery_search' {
            return Search-BonsaiSources $sources $request.arguments.query $request.arguments.includePrerelease `
                $request.arguments.limit 'BonsaiGallery'
        }
        'gallery_import' { return Import-BonsaiGalleryExample $request $sources $framework }
        default { throw "Unknown Gallery operation: $($request.operation)" }
    }
}
