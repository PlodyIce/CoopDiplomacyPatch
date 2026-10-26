<#
.SYNOPSIS
Uploads the built module, out\CoopDiplomacyPatch, to the Steam Workshop with
TaleWorlds' uploader, TaleWorlds.MountAndBlade.SteamWorkshop.exe.

.DESCRIPTION
Run it on the PC where the game is installed, with Steam running and signed in
to the account that owns, or will own, the Workshop item. It writes the
uploader's task file to out\workshop, shows what it will upload and asks
before it starts.

Without -ItemId it creates a new item, private unless -Visibility says
otherwise, with the description from description.bbcode and preview.png as
its image. With -ItemId it uploads a new version of that item, with
-ChangeNotes and preview.png; -UpdateDescription sends description.bbcode as
well, and -Visibility changes who can see the item. Both can also be changed
on the item's page.

With -DryRun it writes the task file and shows it, and uploads nothing.

.EXAMPLE
.\workshop\upload.ps1 -DryRun
.\workshop\upload.ps1
.\workshop\upload.ps1 -ItemId 1234567890 -ChangeNotes "Fixes the war report rows."
.\workshop\upload.ps1 -ItemId 1234567890 -ChangeNotes "First public release." -UpdateDescription -Visibility Public
#>
param(
    [string]$ItemId = "",
    [string]$ChangeNotes = "",
    [ValidateSet("Private", "FriendsOnly", "Public")]
    [string]$Visibility = "Private",
    [switch]$UpdateDescription,
    [string]$GameFolder = "",
    [switch]$DryRun
)

# A new version leaves the item's visibility alone unless it is asked for.
$sendVisibility = -not $ItemId -or $PSBoundParameters.ContainsKey("Visibility")
$sendDescription = -not $ItemId -or $UpdateDescription

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$module = Join-Path $root "out\CoopDiplomacyPatch"
$manifest = Join-Path $module "SubModule.xml"
if (-not (Test-Path $manifest)) {
    throw "No module in $module. Build it first: dotnet build src/CoopDiplomacyPatch.Coop -c Release"
}

# The game folder: given, from local.props as the build uses it, or Steam's default.
if (-not $GameFolder) {
    $props = Join-Path $root "local.props"
    if (Test-Path $props) {
        $GameFolder = ([xml](Get-Content -LiteralPath $props -Raw)).Project.PropertyGroup.GameFolder
    }
}
if (-not $GameFolder) {
    $GameFolder = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
}
$uploader = Join-Path $GameFolder "bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.SteamWorkshop.exe"
if (-not (Test-Path -LiteralPath $uploader)) {
    throw "TaleWorlds' Workshop uploader is not at $uploader. Name the game folder with -GameFolder."
}

$version = ([xml](Get-Content -LiteralPath $manifest -Raw)).Module.Version.value
$image = Join-Path $PSScriptRoot "preview.png"
$tags = @("Utility", "Native", "Singleplayer", "v1.4.8")

# The task file, written with an XML writer so that the description keeps its line breaks.
$out = Join-Path $root "out\workshop"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$task = Join-Path $out ($(if ($ItemId) { "WorkshopUpdate.xml" } else { "WorkshopCreate.xml" }))
$settings = New-Object System.Xml.XmlWriterSettings
$settings.Indent = $true
$settings.OmitXmlDeclaration = $true
$writer = [System.Xml.XmlWriter]::Create($task, $settings)
try {
    $writer.WriteStartElement("Tasks")
    if ($ItemId) {
        $writer.WriteStartElement("GetItem")
        $writer.WriteStartElement("ItemId"); $writer.WriteAttributeString("Value", $ItemId); $writer.WriteEndElement()
        $writer.WriteEndElement()
    } else {
        $writer.WriteStartElement("CreateItem"); $writer.WriteEndElement()
    }
    $writer.WriteStartElement("UpdateItem")
    $writer.WriteStartElement("ModuleFolder"); $writer.WriteAttributeString("Value", $module); $writer.WriteEndElement()
    if ($ItemId) {
        $writer.WriteStartElement("ChangeNotes"); $writer.WriteAttributeString("Value", $ChangeNotes); $writer.WriteEndElement()
    }
    if ($sendDescription) {
        $description = Get-Content -LiteralPath (Join-Path $PSScriptRoot "description.bbcode") -Raw -Encoding UTF8
        $writer.WriteStartElement("ItemDescription"); $writer.WriteAttributeString("Value", $description.Trim()); $writer.WriteEndElement()
    }
    $writer.WriteStartElement("Tags")
    foreach ($tag in $tags) {
        $writer.WriteStartElement("Tag"); $writer.WriteAttributeString("Value", $tag); $writer.WriteEndElement()
    }
    $writer.WriteEndElement()
    $writer.WriteStartElement("Image"); $writer.WriteAttributeString("Value", $image); $writer.WriteEndElement()
    if ($sendVisibility) {
        $writer.WriteStartElement("Visibility"); $writer.WriteAttributeString("Value", $Visibility); $writer.WriteEndElement()
    }
    $writer.WriteEndElement()
    $writer.WriteEndElement()
} finally {
    $writer.Close()
}

Write-Host ""
if ($ItemId) {
    Write-Host "Uploads CoopDiplomacyPatch $version as a new version of Workshop item $ItemId."
    Write-Host "Change notes: $ChangeNotes"
    if ($sendDescription) { Write-Host "Description: replaced with description.bbcode." }
    if ($sendVisibility) { Write-Host "Visibility:  $Visibility." }
} else {
    Write-Host "Creates a new Workshop item for CoopDiplomacyPatch $version, visibility $Visibility."
}
Write-Host "Module:    $module"
Write-Host "Image:     $image"
Write-Host "Task file: $task"
Write-Host ""
if ($DryRun) {
    Get-Content -LiteralPath $task | Write-Host
    Write-Host ""
    Write-Host "Dry run: nothing uploaded."
    exit 0
}
$answer = Read-Host "Upload now? (y/N)"
if ($answer -ne "y") {
    Write-Host "Nothing uploaded."
    exit 1
}

# The Steam library beside the uploader looks for steam_appid.txt in the current folder.
Push-Location -LiteralPath (Split-Path -Parent $uploader)
try {
    & $uploader $task
} finally {
    Pop-Location
}
Write-Host ""
Write-Host "The uploader exited with code $LASTEXITCODE."
Write-Host "The uploader has finished. Without -ItemId, the new item's id is in the address of its page:"
Write-Host "Steam, Workshop, Your Files, CoopDiplomacyPatch."
