param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
. (Join-Path $repo 'HdrTray.ps1')
[Windows.Forms.Application]::EnableVisualStyles()
function Assert($condition,$message) { if(-not $condition) {throw $message} }
if($OutputDirectory) {[void][IO.Directory]::CreateDirectory($OutputDirectory)}
$icon=[LocalHdrMenu.DialogButton].GetField('icon','Instance,NonPublic')
foreach($scale in @(1.0,1.25,1.5,2.0)) {
    foreach($scenario in @('About','OK','YesNo','OKCancel','YesNoCancel','RetryCancel')) {
        $kind=if($scenario -eq 'About') {'OK'} else {$scenario}
        $message="Left click: HDR controls`r`nRight click: Settings and app options`r`nMiddle click: Toggle HDR"
        $version=if($scenario -eq 'About') {'1.1.0'}
        $form=[LocalHdrMenu.DialogMessageForm]::new($message,[Windows.Forms.MessageBoxButtons]$kind,$version)
        try {
            $form.ShowInTaskbar=$false; $form.StartPosition='Manual'; $form.Location=[Drawing.Point]::new(-30000,-30000)
            $form.Scale([Drawing.SizeF]::new($scale,$scale)); $form.Font=[Drawing.Font]::new('Segoe UI',[single](10*$scale))
            $form.Show(); [Windows.Forms.Application]::DoEvents()
            Assert ($form.MessageText.Text -eq $message) 'Message content changed'
            $footer=$form.AcceptButton.Parent
            $links=$form.Controls.Find('GitHubLink',$true)
            $logo=$form.Controls['AboutIcon']
            $expectedIcon=if($kind -eq 'RetryCancel') {'Refresh'} else {'Confirm'}
            Assert ($icon.GetValue($form.AcceptButton).ToString() -eq $expectedIcon) "Missing $expectedIcon icon in $scenario"
            if($scenario -eq 'About') {
                $title=$form.Controls | Where-Object Text -eq 'HDR Control'
                Assert ($logo.Width -ge 48*$scale -and $logo.Width -eq $logo.Height -and $logo.Right -lt $title.Left -and
                    $logo.Top -eq $title.Top -and $logo.Bottom -eq $title.Bottom -and $logo.Bottom -lt $form.MessageText.Parent.Parent.Top) "About icon must fit beside the heading at scale $scale"
                $label=$form.Controls.Find('VersionLabel',$true)[0]
                Assert ($label.Text -eq "Version: $version") 'About version is missing'
                $update=$form.CheckUpdates
                $daily=$form.AutoCheckUpdates
                Assert ($form.Width -le [Windows.Forms.Screen]::FromControl($form).WorkingArea.Width) 'About must fit the screen width'
                if($scale -eq 2.0 -and $form.Width -gt 1024) { $form.Width=1024 }
                Assert ($icon.GetValue($update).ToString() -eq 'Update') 'About must show the update icon'
                $busy=[Windows.Forms.TextRenderer]::MeasureText('Checking for updates...',$update.Font,[Drawing.Size]::Empty,[Windows.Forms.TextFormatFlags]'SingleLine,NoPadding')
                Assert ($busy.Width + 34*$scale -le $update.ClientSize.Width) "Checking for updates and its icon must fit at scale $scale"
                Assert ($daily.Left -ge $update.Right -and $daily.Right -le $form.AcceptButton.Left -and $daily.Top -eq $update.Top -and
                    $daily.Width -ge ([Windows.Forms.TextRenderer]::MeasureText($daily.Text,$daily.Font).Width + 32*$scale)) 'Daily update checkbox must fit beside the update button'
                $ok=[Windows.Forms.TextRenderer]::MeasureText('OK',$form.AcceptButton.Font,[Drawing.Size]::Empty,[Windows.Forms.TextFormatFlags]'SingleLine,NoPadding')
                Assert ($ok.Width + 34*$scale -le $form.AcceptButton.ClientSize.Width) "OK and its icon must fit at scale $scale"
                Assert ($update.Parent -eq $footer -and $footer.Bottom -eq $form.ClientSize.Height -and $update.Left -eq $footer.Padding.Left -and $update.Top -eq $form.AcceptButton.Top -and $update.Right -lt $form.AcceptButton.Left) 'Update button should sit at the bottom left, aligned with OK'
                $form.SetUpToDate($true)
                $status=$form.Controls.Find('UpdateStatus',$true)[0]
                Assert ($status.TextAlign -eq 'MiddleLeft') 'Update confirmation text must be left aligned'
                $size=$status.GetPreferredSize([Drawing.Size]::Empty)
                Assert ($status.Parent -eq $label.Parent -and $status.Left -gt $label.Right -and $status.Top -eq $label.Top -and
                    $status.Width -ge $size.Width -and $status.Height -ge $size.Height -and $status.Right -le $status.Parent.ClientSize.Width) "Update confirmation must fit beside the version at scale $scale"
                $form.SetUpToDate($false)
                Assert ($status.Text -eq '') 'A new check should clear the previous result'
                $form.SetAvailableVersion('1.10.0')
                Assert ($status.Right -le $form.MessageText.Parent.Parent.ClientSize.Width -and $status.Width -ge $status.PreferredWidth) "Available version must fit at scale $scale"
                $form.SetAvailableVersion('')
                Assert ($links.Count -eq 1 -and $links[0] -is [Windows.Forms.LinkLabel] -and $links[0].LinkBehavior -eq 'AlwaysUnderline' -and
                    $links[0].TabStop -and $links[0].AccessibleRole -eq 'Link') 'About needs an underlined, keyboard-accessible GitHub link'
                Assert ($form.ActiveControl -eq $form.AcceptButton) 'About should open with focus on OK'
                Assert ($links[0].Top -ge $form.MessageText.Bottom -and $links[0].Bottom -le $form.MessageText.Parent.Parent.ClientSize.Height) "GitHub link must fit below the About text at scale $scale"
            } else { Assert ($links.Count -eq 0 -and $null -eq $logo) 'Unexpected GitHub link or app logo outside About' }
            foreach($button in $footer.Controls) {
                if($button -is [LocalHdrMenu.DialogButton] -and $button.DialogResult -in 'No','Cancel') {
                    Assert ($icon.GetValue($button).ToString() -eq 'Close') "Missing Close icon on $($button.Text) in $kind"
                }
                Assert ($button.Right -le $footer.ClientSize.Width -and $button.Bottom -le $footer.ClientSize.Height) 'Message button clipped at scaled size'
            }
            Assert ($form.MessageText.Width -le $form.MessageText.Parent.ClientSize.Width) 'Message text exceeds body width'
            if($OutputDirectory -and $scale -eq 1.0 -and $scenario -eq 'About') {
                $form.SetUpToDate($true)
                $bitmap=[Drawing.Bitmap]::new($form.Width,$form.Height)
                try {$form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height)); $bitmap.Save((Join-Path $OutputDirectory 'MessageForm.png'))}
                finally {$bitmap.Dispose()}
            }
            $expected=if($kind -like 'Yes*') {'Yes'} elseif($kind -eq 'RetryCancel') {'Retry'} else {'OK'}
            $form.AcceptButton.PerformClick()
            Assert ($form.DialogResult.ToString() -eq $expected) 'Message acceptance result changed'
            $form.CancelButton.PerformClick()
            $expected=if($kind -eq 'YesNo') {'No'} elseif($kind -eq 'OK') {'OK'} else {'Cancel'}
            Assert ($form.DialogResult.ToString() -eq $expected) 'Message cancellation result changed'
        } finally {$form.Dispose()}
    }
}
'PASS: message text, button results, keyboard defaults, and layout at 100-200% scale.'
