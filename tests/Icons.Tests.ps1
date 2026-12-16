# Exercise the .NET Framework / Windows renderer used by NotifyIcon.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$repo=Split-Path $PSScriptRoot
$expected=@{HdrEnabled=1;HdrEnabledPaused=1;HdrAutoEnabled=1;HdrAutoExit=1;HdrAutoIdle=2;HdrDisabled=2;HdrUnavailable=0;HdrEnableAction=1;HdrDisableAction=2;HdrUnavailableAction=0}
foreach($name in $expected.Keys) {
    foreach($size in @(16,20,24,32,48,64)) {
        $icon=[Drawing.Icon]::new((Join-Path $repo ($name+'.ico')),[Drawing.Size]::new($size,$size))
        $bitmap=[Drawing.Bitmap]::new($size,$size)
        $g=[Drawing.Graphics]::FromImage($bitmap)
        try {
            $g.Clear([Drawing.Color]::Transparent)
            $g.DrawIcon($icon,0,0)
            if ($size -eq 16 -and $name -in @('HdrDisabled','HdrEnabledPaused','HdrAutoIdle','HdrAutoEnabled','HdrAutoExit')) {
                # Read the dark symbol inside the colored badge. Color alone cannot distinguish play from pause.
                $rows = foreach ($y in 9..12) {
                    -join $(foreach ($x in 8..13) { if ($bitmap.GetPixel($x,$y).G -lt 110) { '#' } else { '.' } })
                }
                $symbol = if ($name -in @('HdrDisabled','HdrEnabledPaused')) { @('.#..#.') * 4 }
                          elseif ($name -eq 'HdrAutoExit') { @('...##.','.####.','.####.','...##.') }
                          else { @('.##...','.####.','.####.','.##...') }
                if (($rows -join '/') -ne ($symbol -join '/')) { throw "$name rendered the wrong tray badge: $rows" }
            }
            $counts=@(0,0,0)
            for($x=0;$x -lt $size;$x++) {for($y=0;$y -lt $size;$y++) {
                $p=$bitmap.GetPixel($x,$y)
                if($p.A -lt 128) {continue}
                # Count amber shading as yellow only, even where red is the strongest channel.
                if($p.R -gt $p.B*2 -and $p.G -gt $p.B*2 -and $p.G -ge $p.R*.4) {$counts[2]++}
                elseif($p.R -gt $p.G*1.4 -and $p.R -gt $p.B*1.4) {$counts[0]++}
                elseif($p.G -gt $p.R*1.4 -and $p.G -gt $p.B*1.1) {$counts[1]++}
            }}
            $correct=$counts[$expected[$name]]
            $other=($counts | Measure-Object -Sum).Sum-$correct
            if($correct -lt $size -or $other -gt [Math]::Max(2,$correct*.05)) {
                throw "$name at $size pixels rendered with incorrect colors: $counts"
            }
        } finally {$g.Dispose();$bitmap.Dispose();$icon.Dispose()}
    }
}
'PASS: all tray and action icons render with the correct status colors at 16, 20, 24, 32, 48, and 64 pixels.'

. (Join-Path $repo 'HdrTray.ps1')
if ('HdrSdrMenu.ico' -notin (Get-HdrPackageFiles)) { throw 'Setup must include the app and notification icon' }
$expectedIcon=[IO.File]::ReadAllBytes((Join-Path $repo 'HdrSdrMenu.ico'))
foreach ($form in @([LocalHdrMenu.SettingsForm]::new(), (New-HdrAboutWindow), [LocalHdrMenu.DialogMessageForm]::new('Message','OK'))) {
    $stream=[IO.MemoryStream]::new()
    try {
        $form.Icon.Save($stream)
        if (-not [Linq.Enumerable]::SequenceEqual($stream.ToArray(),$expectedIcon)) { throw "Wrong app icon for $($form.GetType().Name)" }
    } finally { $stream.Dispose(); $form.Dispose() }
}
'PASS: Settings, About and messages share the packaged app icon.'

# Draw through the same menu item mapping as a real popup, without opening it.
$draw=[LocalHdrMenu.TrayMenuRenderer].GetMethod('DrawGlyph',[Reflection.BindingFlags]'Static,NonPublic')
foreach($side in 16,20,24,32) {
    $bitmap=[Drawing.Bitmap]::new($side,$side)
    $bitmap.SetResolution(6*$side,6*$side)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $item=[LocalHdrMenu.TrayStatusItem]::new()
    try {
        $item.AutoSize=$false
        $item.Size=$bitmap.Size
        foreach($name in 'Displays','HdrStatus','RefreshDisplays','HdrAction','AutoHdrPreference','AppSettings','AvailableUpdate','About','ExitAction') {
            $item.Name=$name
            if($name -eq 'HdrStatus') { $item.SetCombinedStatus('HDR: Mixed','Automatic HDR is paused') }
            else { $item.Tag=$null; $item.Text='Enable HDR' }
            $g.Clear([Drawing.Color]::Transparent)
            [void]$draw.Invoke($null,@($g,$item,0,[Drawing.Color]::White))
            $pixels=0
            for($x=0;$x -lt $side;$x++) { for($y=0;$y -lt $side;$y++) {
                if($bitmap.GetPixel($x,$y).A -ge 128) { $pixels++ }
            }}
            if($pixels -lt $side*2) { throw "Missing $name menu icon at $side pixels" }
            if($name -eq 'HdrStatus' -and -not [Windows.Forms.SystemInformation]::HighContrast) {
                $left=$bitmap.GetPixel(2,$side/2)
                $right=$bitmap.GetPixel($side-3,$side/2)
                if($left.G -le $left.R -or $right.R -le $right.B) { throw "Mixed status lost its teal or gold half at $side pixels" }
            }
        }
    } finally { $item.Dispose(); $g.Dispose(); $bitmap.Dispose() }
}
'PASS: both tray menus render their icons and mixed HDR status at 100-200% scale.'
