param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path @((Join-Path $repo 'TrayTheme.cs'),(Join-Path $repo 'ProfilesUi.cs')) -ReferencedAssemblies System.Windows.Forms,System.Drawing,UIAutomationProvider,UIAutomationTypes,WindowsBase
[Windows.Forms.Application]::EnableVisualStyles()
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ProfileInput {
    [DllImport("user32")] public static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wparam,IntPtr lparam);
}
'@
function Send-ProfileClick($List,$X,$Index,[int]$ReleaseIndex=$Index) {
    foreach($message in 0x201,0x202) {
        $down=$message -eq 0x201
        $row=if($down){$List.GetItemRect($Index)}else{$List.GetItemRect($ReleaseIndex)}
        $point=[IntPtr]($X -bor (($row.Top+($row.Height -shr 1)) -shl 16))
        [void][ProfileInput]::SendMessage($List.Handle,$message,[IntPtr][int]$down,$point)
    }
}
function Assert($Condition,$Message) { if (-not $Condition) { throw $Message } }
function Get-AliasTextBounds($Grid,$Color) {
    $bounds=$Grid.GetCellDisplayRectangle($Grid.CurrentCell.ColumnIndex,$Grid.CurrentCell.RowIndex,$true)
    $bitmap=[Drawing.Bitmap]::new($Grid.Width,$Grid.Height)
    try {
        $Grid.DrawToBitmap($bitmap,$Grid.ClientRectangle)
        $left=$bounds.Right; $right=-1; $top=$bounds.Bottom; $bottom=-1
        $ink=$Color.ToArgb()
        for($y=$bounds.Top+2;$y -lt $bounds.Bottom-2;$y++) {
            for($x=$bounds.Left+2;$x -lt $bounds.Right-2;$x++) {
                if($bitmap.GetPixel($x,$y).ToArgb() -ne $ink) { continue }
                $left=[Math]::Min($left,$x); $right=[Math]::Max($right,$x)
                $top=[Math]::Min($top,$y); $bottom=[Math]::Max($bottom,$y)
            }
        }
        Assert ($right -ge $left) 'Alias text was not rendered'
        return [Drawing.Rectangle]::FromLTRB($left,$top,$right+1,$bottom+1)
    } finally { $bitmap.Dispose() }
}
function Check-Controls($Parent,$Name) {
    foreach($control in $Parent.Controls) {
        if ($control.Visible -and $control -is [Windows.Forms.CheckBox]) {
            $label=[Windows.Forms.TextRenderer]::MeasureText($control.Text,$control.Font)
            Assert ($control.Width -ge $label.Width+32*$control.Font.Size/10) "Clipped checkbox in $Name ($($control.Text))"
        }
        if ($control.Visible -and $control -is [LocalHdrMenu.DialogComboBox] -and $control.Items.Count) {
            $widest=($control.Items | ForEach-Object { [Windows.Forms.TextRenderer]::MeasureText($control.GetItemText($_),$control.Font).Width } | Measure-Object -Maximum).Maximum
            $spare=($control.Width-$widest)*10/$control.Font.Size
            Assert ($spare -ge 48 -and $spare -le 88) "Dropdown in $Name must fit its longest choice without excess space ($($control.Text))"
        }
        if ($control.Visible -and $Parent -is [Windows.Forms.Form] -and $Parent.AutoScroll) {
            Assert ($Parent.DisplayRectangle.Contains($control.Bounds)) "Control outside scroll area in $Name ($($control.Text))"
        } elseif ($control.Visible -and $Parent -isnot [Windows.Forms.TabControl]) {
            Assert ($control.Left -ge 0 -and $control.Top -ge 0 -and $control.Right -le $Parent.ClientSize.Width+2 -and $control.Bottom -le $Parent.ClientSize.Height+2) ('Control outside '+$Name+': '+$control.GetType().Name+' '+$control.Text)
        }
        if ($control -is [Windows.Forms.DataGridView] -or $control -is [Windows.Forms.ListView] -or $control -is [Windows.Forms.NumericUpDown]) { continue }
        Check-Controls $control $Name
    }
}
if ($OutputDirectory) { [void][IO.Directory]::CreateDirectory($OutputDirectory) }
foreach ($scale in @(1.0,1.25,1.5,2.0)) {
    foreach ($name in @('GameRuleForm','PresetForm','ShortcutForm','ProfileSettingsForm','GameListsForm')) {
        $form=New-Object ('LocalHdrMenu.'+$name)
        try {
            switch ($name) {
                'GameRuleForm' { $form.Executable.Text='ExampleGame.exe'; $form.RuleEnabled.Checked=$true; $form.AddTarget(('A'*64),'Main OLED',$true); $form.AddTarget(('B'*64),'Secondary HDR display',$false) }
                'PresetForm' { $form.PresetName.Text='Gaming'; $form.AddDisplay(('A'*64),'NE160QDM-NM4',$true,$true,2750,2200,$true); $form.AddDisplay(('B'*64),'External monitor',$false,$false,$null,$null,$false) }
                'ShortcutForm' {
                    $form.Modifiers=3; $form.Key.SelectedItem=[Windows.Forms.Keys]::H; $form.AddTarget(('A'*64),'Main OLED',$true)
                    $form.AddPreset('one','Gaming'); $form.AddPreset('two','Living room evening'); $form.Preset.SelectedIndex=0
                }
                'ProfileSettingsForm' {
                    $form.ExitPolicy.SelectedIndex=1
                    $form.AddMonitor([LocalHdrMenu.MonitorAlias]@{Key='A'*64;ModelName='Example OLED monitor';Alias='Main'})
                    $form.AddMonitor([LocalHdrMenu.MonitorAlias]@{Key='B'*64;ModelName='Second monitor';Alias='Side'})
                    $presets=@([LocalHdrMenu.DisplayChoice]::new('example','Gaming'))
                    $shortcuts=@([LocalHdrMenu.DisplayChoice]::new('example','Ctrl+Alt+H - Gaming'))
                    $form.SetProfileLists($presets,$shortcuts)
                }
                'GameListsForm' { $form.AddRow('Installed','ExampleGame.exe','Watching',''); $form.FinishRows() }
            }
            if($name -in 'ProfileSettingsForm','GameListsForm') {
                # Size these resizable pages before scaling so Windows doesn't clip the scaled controls.
                $available=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Height-($form.Height-$form.ClientSize.Height)
                if($form.ClientSize.Height*$scale -gt $available) {
                    $form.MinimumSize=[Drawing.Size]::Empty
                    $form.ClientSize=[Drawing.Size]::new($form.ClientSize.Width,[Math]::Floor($available/$scale))
                }
            }
            $form.Scale([Drawing.SizeF]::new($scale,$scale)); $form.Font=[Drawing.Font]::new('Segoe UI',[single](10*$scale))
            $form.ShowInTaskbar=$false; $form.StartPosition='Manual'; $form.Location=[Drawing.Point]::new(-30000,-30000)
            $form.Show(); [Windows.Forms.Application]::DoEvents(); $form.PerformLayout()
            Check-Controls $form ($name+' at '+$scale)
            if($name -in 'GameRuleForm','ShortcutForm') {
                foreach($button in $form.AcceptButton,$form.CancelButton) {
                    $form.ScrollControlIntoView($button)
                    Assert ($form.ClientRectangle.Contains($button.Bounds)) "$name must keep $($button.Text) reachable at scale $scale"
                }
                $form.AutoScrollPosition=[Drawing.Point]::Empty
            }
            if($name -eq 'PresetForm') {
                $label=$form.Controls | Where-Object Text -eq 'Preset name'
                Assert ($label.Right -lt $form.PresetName.Left) "Label overlaps preset name at scale $scale"
                $list=$form.Displays
                $body=$list.Parent
                $details=$form.HdrOn.Parent
                Assert ($list.SelectedIndex -eq 0 -and $form.HdrOn.Checked -and $form.Slider.Visible -and $form.SetAll.Visible) "Preset details missing at scale $scale"
                Assert ($list.ItemHeight -ge 2*$list.Font.Height -and $list.Right -lt $details.Left) "Monitor list overlaps its details at scale $scale"
                Assert ($form.Percent.Left -gt $form.Slider.Right -and $form.KeepCurrent.Bottom -lt $form.Percent.Top) "SDR controls overlap at scale $scale"
                $original=$form.ClientSize
                $form.ClientSize=[Drawing.Size]::new($original.Width+160,$original.Height+120)
                Check-Controls $form ("Resized preset at "+$scale)
                Assert ($form.PresetName.Right -eq $body.Right -and $list.Right -lt $details.Left) "Preset panes misaligned after resizing at scale $scale"
                foreach($button in @($form.AcceptButton,$form.CancelButton)) {
                    Assert ($button.Top -gt $body.Bottom) "Preset overlaps $($button.Text) after resizing at scale $scale"
                }
                $form.ClientSize=$original
            }
            foreach($tabs in @($form.Controls | Where-Object { $_ -is [LocalHdrMenu.DialogTabs] })) {
                $headers=@($tabs.Controls | Where-Object AccessibleRole -eq PageTab | Sort-Object TabIndex)
                $caption=$form.Controls | Where-Object Tag -eq 'muted'
                if($name -eq 'ProfileSettingsForm') {
                    $descriptions=@('*game exits*monitors*','*SDR brightness*Double-click a preset*','*keyboard shortcuts*HDR*apply a preset*')
                    $preset=$form.AddPresetButton; $shortcut=$form.AddShortcutButton
                    Assert ($preset.Text -eq 'Add preset' -and $shortcut.Text -eq 'Add shortcut') 'Incorrect profile action labels'
                    Assert (!$preset.Visible -and !$shortcut.Visible) 'Automation and monitors must open without Add buttons'
                    $preset.add_Click({ $script:added+='P' })
                    $shortcut.add_Click({ $script:added+='S' })
                    $form.Monitors.CurrentCell=$form.Monitors.Rows[0].Cells['Alias']
                    [void]$form.Monitors.Focus()
                    Assert ($form.Monitors.BeginEdit($false)) 'Alias editor did not open before switching tabs'
                    $form.Monitors.EditingControl.Text='Main display'
                    $tabs.SelectedIndex=1
                    Assert ($form.Monitors.Rows[0].Cells['Alias'].Value -eq 'Main display') 'Switching tabs discarded a pending monitor name'
                    $tabs.SelectedIndex=0
                } else {
                    $descriptions=@('*HDR automatically*first detected*','*community list*Refresh*','*manually*exclusions*Double-click*')
                }
                for($page=0;$page -lt $tabs.TabPages.Count;$page++) {
                    if($page -gt 0) {
                        Assert ($headers[$page].Cursor -eq [Windows.Forms.Cursors]::Hand) 'Inactive tab must show the hand cursor'
                        $headers[$page].PerformClick()
                        Assert ($headers[$page-1].Cursor -eq [Windows.Forms.Cursors]::Hand) 'Previous tab must become clickable again'
                    }
                    Assert ($tabs.SelectedIndex -eq $page) 'Click must select an inactive tab'
                    Assert ($headers[$page].Cursor -eq [Windows.Forms.Cursors]::Default) 'Selected tab must show the default cursor'
                    $script:tabClicked=$false
                    $headers[$page].add_Click({ $script:tabClicked=$true })
                    $headers[$page].PerformClick()
                    Assert (!$script:tabClicked) 'Selected tab must ignore clicks'
                    [Windows.Forms.Application]::DoEvents(); $form.PerformLayout()
                    Check-Controls $form ($name+' page '+$page+' at '+$scale)
                    Assert ($tabs.Left -eq 0 -and $tabs.Width -eq $form.ClientSize.Width -and $tabs.TabPages[$page].Top -eq $headers[$page].Bottom) "Extra padding around $name tab $page at scale $scale"
                    Assert (@($tabs.TabPages | Where-Object Visible).Count -eq 1) 'Navigation must show exactly one page'
                    Assert ($caption.Text -like $descriptions[$page]) "Wrong description on $($tabs.TabPages[$page].Text)"
                    Assert ($caption.PreferredWidth -le $caption.Width) "Clipped description on $name page $page at scale $scale"
                    if($name -eq 'ProfileSettingsForm') {
                        Assert ($preset.Visible -eq ($page -eq 1)) 'Add preset must appear only on Presets'
                        Assert ($shortcut.Visible -eq ($page -eq 2)) 'Add shortcut must appear only on Keyboard shortcuts'
                    }
                    if($name -eq 'ProfileSettingsForm' -and $page -eq 0) {
                        $form.SetDiagnosticsCopied($true)
                        $status=$form.Controls.Find('DiagnosticsStatus',$true)[0]
                        Assert ($status.Visible -and $status.Text -ceq (([string][char]0x2713)+' Copied to clipboard') -and $status.PreferredWidth -le $status.Width) "Missing or clipped diagnostics check mark at scale $scale"
                        $form.SetDiagnosticsCopied($false)
                        Assert ($status.Text -eq '') 'Diagnostics confirmation did not clear'
                        $grid=$form.Monitors
                        $buffered=$grid.GetType().GetProperty('DoubleBuffered',[Reflection.BindingFlags]'Instance,NonPublic')
                        Assert ($buffered.GetValue($grid)) 'Monitor names and aliases must paint together with the cell background'
                        $exitWidth=$form.ExitPolicy.Width
                        $form.Width+=160
                        Assert ($form.ExitPolicy.Width -eq $exitWidth) "Exit policy stretched when resizing at scale $scale"
                        $form.Width-=160
                        Assert ($grid.Left -eq 0 -and $grid.Width -eq $grid.Parent.ClientSize.Width -and $grid.Bottom -eq $grid.Parent.ClientSize.Height) "Monitor grid must fill the remaining space at scale $scale"
                        $grid.CurrentCell=$grid.Rows[0].Cells['Alias']
                        [void]$grid.Focus()
                        $savedBounds=Get-AliasTextBounds $grid $grid.CurrentCell.InheritedStyle.SelectionForeColor
                        Assert ($grid.BeginEdit($false)) 'Alias editor did not open'
                        $grid.EditingControl.Select($grid.EditingControl.TextLength,0)
                        $editingBounds=Get-AliasTextBounds $grid $grid.EditingControl.ForeColor
                        Assert ($savedBounds -eq $editingBounds) "Alias text moved from $savedBounds to $editingBounds on entering edit mode at scale $scale"
                        $grid.EditingControl.Text='Gaming display'
                        $editedBounds=Get-AliasTextBounds $grid $grid.EditingControl.ForeColor
                        Assert ($grid.EndEdit()) 'Alias edit did not commit'
                        $committedBounds=Get-AliasTextBounds $grid $grid.CurrentCell.InheritedStyle.SelectionForeColor
                        Assert ($editedBounds -eq $committedBounds) "Alias text moved from $editedBounds to $committedBounds on saving at scale $scale"
                    }
                    if($name -eq 'ProfileSettingsForm' -and $page -gt 0) {
                        $list,$add,$edit,$delete,$expected=if($page -eq 1) {
                            $form.Presets,$preset,$form.EditPreset,$form.DeletePreset,'P'
                        } else {
                            $form.Shortcuts,$shortcut,$form.EditShortcut,$form.DeleteShortcut,'S'
                        }
                        $listName=$tabs.TabPages[$page].Text
                        Assert ($caption.Right -lt $add.Left) "$listName action crowds the description at scale $scale"
                        Assert ($add.Bottom -lt $tabs.Top -and $add.Right -eq $form.ClientSize.Width) "$listName action misaligned at scale $scale"
                        $script:added=''
                        $add.PerformClick()
                        Assert ($tabs.SelectedIndex -eq $page -and $script:added -eq $expected) "$listName must open its editor once and stay on the same tab"
                        Assert (!@($list.Controls | Where-Object { $_ -is [Windows.Forms.Button] }).Count) "$listName must not duplicate Add in the table header"
                        Assert ($add.Enabled -and !$edit.Enabled -and !$delete.Enabled) "$listName must allow only Add without a selection"
                        Assert ($list.Left -eq 0 -and $list.Top -eq 0 -and $list.Width -eq $list.Parent.ClientSize.Width) "$listName must fill its tab width at scale $scale"
                        if($scale -eq 1) {
                            $original=$list.ClientSize
                            $form.Width+=160
                            $form.Width-=160
                            [Windows.Forms.Application]::DoEvents()
                            Assert ($list.ClientSize -eq $original) "$listName retained a scrollbar after shrinking the window"
                        }
                        foreach($count in @(1,80,0)) {
                            $list.BeginUpdate()
                            $list.Items.Clear()
                            for($i=0;$i -lt $count;$i++) { [void]$list.Items.Add("Example $i") }
                            $list.EndUpdate()
                            [Windows.Forms.Application]::DoEvents()
                            Assert ($list.Columns[0].Width -eq $list.ClientSize.Width) "$listName header leaves unused space or overflows with $count rows at scale $scale"
                        }
                        $script:added=''
                        [void][ProfileInput]::SendMessage($list.Handle,0x100,[IntPtr]45,[IntPtr]0)
                        Assert ($script:added -eq $expected) "Insert in $listName must trigger the matching Add button once"
                        $handle=$list.Handle
                        $click=$list.GetType().GetMethod('OnColumnClick',[Reflection.BindingFlags]'Instance,NonPublic')
                        $column=[Windows.Forms.ColumnClickEventArgs]::new(0)
                        $click.Invoke($list,@($column))
                        Assert ($list.Handle -eq $handle) "Sorting the empty $listName list recreated its window"
                        $selected=$list.Items.Add('Zulu')
                        [void]$list.Items.Add('Alpha')
                        $selected.Selected=$true
                        Assert ($edit.Enabled -and $delete.Enabled) "$listName must allow Edit and Delete with a selection"
                        Assert ($list.Items[0].Text -eq 'Alpha') "$listName did not keep ascending order when populated"
                        $click.Invoke($list,@($column))
                        Assert ($list.Handle -eq $handle -and $list.Items[0] -eq $selected -and $selected.Selected) "Reversing $listName must sort in place and keep the selection"
                        $script:edited=$script:deleted=''
                        $edit.add_Click({ $script:edited=$list.SelectedItems[0].Text })
                        $delete.add_Click({ $script:deleted=$list.SelectedItems[0].Text })
                        $actionWidth=[LocalHdrMenu.DialogListView].GetProperty('ActionWidth',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($list)
                        $trash=$list.ClientSize.Width-($actionWidth -shr 1)
                        Send-ProfileClick $list $trash 0 1
                        Assert (!$script:deleted) "Dragging across $listName rows triggered a delete"
                        Send-ProfileClick $list ($trash-$actionWidth) 1
                        Send-ProfileClick $list $trash 0
                        Assert ($script:edited -eq 'Alpha' -and $script:deleted -eq 'Zulu') "$listName row icons targeted the wrong item after sorting at $scale"
                        [void][ProfileInput]::SendMessage($list.Handle,0x100,[IntPtr]113,[IntPtr]0)
                        Assert ($script:edited -eq 'Zulu') "$listName F2 did not edit the selected row"
                        $selected.Selected=$false
                        Assert (!$edit.Enabled -and !$delete.Enabled) "$listName must disable Edit and Delete after deselection"
                        $selected.Selected=$true
                        $form.SetProfileLists($presets,$shortcuts)
                        Assert (!$edit.Enabled -and !$delete.Enabled) "$listName must disable Edit and Delete after refreshing the list"
                    }
                    if($name -eq 'GameListsForm') {
                        $list=@($tabs.TabPages[$page].Controls | Where-Object { $_ -is [Windows.Forms.ListView] })[0]
                        if($list.Items.Count) {
                            $list.Items[0].Selected=$true; [Windows.Forms.Application]::DoEvents()
                            Assert ($form.SelectedExecutable -eq 'ExampleGame.exe' -and $form.LaunchButton.Enabled) 'Selected game action unavailable'
                        } else { Assert (-not $form.LaunchButton.Enabled) 'Empty page must disable game actions' }
                    }
                }
                $tabs.SelectedIndex=0
                Assert ($caption.Text -like $descriptions[0]) "Returning to the first tab did not restore the $name description"
            }
            if ($OutputDirectory -and $scale -eq 1.0) {
                $bitmap=[Drawing.Bitmap]::new($form.Width,$form.Height)
                try { $form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height)); $bitmap.Save((Join-Path $OutputDirectory ($name+'.png')),[Drawing.Imaging.ImageFormat]::Png) }
                finally { $bitmap.Dispose() }
            }
        } finally { $form.Dispose() }
    }
}
'PASS: five editor layouts at 100%, 125%, 150%, and 200% scale.'
