#requires -Version 5.1
# Cronômetro de aula — módulo do Toolkit do Veyon Sync (2.2.4).
# Janela própria (WPF do Windows, sem nada para instalar). Não mexe em nada do computador.
# Teclas: Espaço = iniciar/pausar · R = zerar · F11 = tela cheia · T = sempre visível · Esc = sair da tela cheia
param([int]$Minutes = 10)
$ErrorActionPreference = 'Stop'

# Esconde a janela preta do PowerShell: só a do cronômetro aparece.
Add-Type -Name Win -Namespace VsCron -MemberDefinition '[DllImport("kernel32.dll")] public static extern System.IntPtr GetConsoleWindow(); [DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int n);'
[void][VsCron.Win]::ShowWindow([VsCron.Win]::GetConsoleWindow(), 0)

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Cronômetro de aula — Veyon Sync" Width="760" Height="460" MinWidth="480" MinHeight="320"
        WindowStartupLocation="CenterScreen" Background="#0B1220" Foreground="#E6EDF7" FontFamily="Segoe UI">
    <Window.Resources>
        <Style TargetType="Button">
            <Setter Property="Foreground" Value="#E6EDF7"/>
            <Setter Property="Background" Value="#16223A"/>
            <Setter Property="BorderBrush" Value="#2A3A57"/>
            <Setter Property="Padding" Value="14,7"/>
            <Setter Property="Margin" Value="0,0,8,8"/>
            <Setter Property="FontFamily" Value="Bahnschrift"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Cursor" Value="Hand"/>
        </Style>
    </Window.Resources>
    <Grid Margin="24">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>
        <DockPanel x:Name="Top">
            <TextBlock DockPanel.Dock="Right" x:Name="Hint" FontSize="12" Foreground="#7A8699" VerticalAlignment="Center"
                       Text="Espaço iniciar/pausar · R zerar · F11 tela cheia · T sempre visível"/>
            <TextBlock FontFamily="Bahnschrift" FontSize="14" Foreground="#22D3EE" Text="CRONÔMETRO DE AULA"/>
        </DockPanel>
        <Viewbox Grid.Row="1" Margin="0,10">
            <TextBlock x:Name="Clock" FontFamily="Consolas" FontWeight="SemiBold" Text="10:00"/>
        </Viewbox>
        <Border Grid.Row="2" Height="6" CornerRadius="3" Background="#16223A" Margin="0,0,0,14">
            <Border x:Name="Bar" HorizontalAlignment="Left" CornerRadius="3" Background="#22D3EE" Width="0"/>
        </Border>
        <StackPanel Grid.Row="3" x:Name="Controls">
            <WrapPanel x:Name="Presets"/>
            <WrapPanel>
                <Button x:Name="Start" Content="INICIAR" Background="#2563EB" BorderBrush="#2563EB" MinWidth="110"/>
                <Button x:Name="Reset" Content="ZERAR"/>
                <Button x:Name="Minus" Content="− 1 MIN"/>
                <Button x:Name="Plus" Content="+ 1 MIN"/>
                <Button x:Name="Full" Content="TELA CHEIA"/>
                <CheckBox x:Name="OnTop" Content="Sempre visível" Foreground="#AAB4C3" VerticalAlignment="Center" Margin="6,0,0,8"/>
            </WrapPanel>
        </StackPanel>
    </Grid>
</Window>
'@

$win = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $xaml))
$ui = @{}
foreach ($n in 'Clock', 'Bar', 'Presets', 'Start', 'Reset', 'Minus', 'Plus', 'Full', 'OnTop', 'Controls', 'Top') { $ui[$n] = $win.FindName($n) }

$state = @{ Total = [TimeSpan]::FromMinutes([Math]::Max(1, [Math]::Min(600, $Minutes))); Left = $null; Running = $false; EndAt = $null; Done = $false }
$state.Left = $state.Total
$brushNormal = [Windows.Media.BrushConverter]::new().ConvertFrom('#E6EDF7')
$brushWarn = [Windows.Media.BrushConverter]::new().ConvertFrom('#F5B524')
$brushEnd = [Windows.Media.BrushConverter]::new().ConvertFrom('#F87171')

function Show-Time {
    $t = $state.Left
    if ($t -lt [TimeSpan]::Zero) { $t = [TimeSpan]::Zero }
    $ui.Clock.Text = if ($t.TotalHours -ge 1) { '{0}:{1:mm}:{1:ss}' -f [int][Math]::Floor($t.TotalHours), $t } else { '{0:mm}:{0:ss}' -f $t }
    $ui.Clock.Foreground = if ($state.Done) { $brushEnd } elseif ($t.TotalSeconds -le 60 -and $state.Running) { $brushWarn } else { $brushNormal }
    $parent = $ui.Bar.Parent.ActualWidth
    $ui.Bar.Width = if ($state.Total.TotalSeconds -gt 0 -and $parent -gt 0) { $parent * [Math]::Max(0, $t.TotalSeconds) / $state.Total.TotalSeconds } else { 0 }
    $ui.Start.Content = if ($state.Running) { 'PAUSAR' } elseif ($state.Left -lt $state.Total -and -not $state.Done) { 'CONTINUAR' } else { 'INICIAR' }
}

function Set-Total([double]$min) {
    $state.Running = $false; $state.Done = $false
    $state.Total = [TimeSpan]::FromMinutes([Math]::Max(1, [Math]::Min(600, $min)))
    $state.Left = $state.Total
    Show-Time
}

function Toggle-Run {
    if ($state.Done) { Set-Total $state.Total.TotalMinutes; return }
    if ($state.Running) { $state.Running = $false; $state.Left = $state.EndAt - [DateTime]::Now }
    else { $state.Running = $true; $state.EndAt = [DateTime]::Now + $state.Left }
    Show-Time
}

function Toggle-Full {
    if ($win.WindowStyle -eq 'None') {
        $win.WindowStyle = 'SingleBorderWindow'; $win.WindowState = 'Normal'; $ui.Controls.Visibility = 'Visible'; $ui.Top.Visibility = 'Visible'
    } else {
        $win.WindowStyle = 'None'; $win.WindowState = 'Maximized'; $ui.Controls.Visibility = 'Collapsed'; $ui.Top.Visibility = 'Collapsed'
    }
}

foreach ($m in 5, 10, 15, 20, 30, 45, 50) {
    $b = New-Object System.Windows.Controls.Button
    $b.Content = "$m MIN"; $b.Tag = $m
    $b.Add_Click({ param($s, $e) Set-Total ([double]$s.Tag) })
    [void]$ui.Presets.Children.Add($b)
}
$ui.Start.Add_Click({ Toggle-Run })
$ui.Reset.Add_Click({ Set-Total $state.Total.TotalMinutes })
$ui.Plus.Add_Click({
    if ($state.Done) { $state.Left = [TimeSpan]::Zero; $state.Done = $false }
    if ($state.Running) { $state.EndAt = $state.EndAt.AddMinutes(1); $state.Left = $state.EndAt - [DateTime]::Now }
    else { $state.Left = $state.Left.Add([TimeSpan]::FromMinutes(1)) }
    if ($state.Left -gt $state.Total) { $state.Total = $state.Left }
    Show-Time })
$ui.Minus.Add_Click({
    if ($state.Running) { $state.EndAt = $state.EndAt.AddMinutes(-1) } else { $state.Left = [TimeSpan]::FromSeconds([Math]::Max(0, $state.Left.TotalSeconds - 60)) }
    Show-Time })
$ui.Full.Add_Click({ Toggle-Full })
$ui.OnTop.Add_Checked({ $win.Topmost = $true })
$ui.OnTop.Add_Unchecked({ $win.Topmost = $false })
$win.Add_SizeChanged({ Show-Time })
$win.Add_KeyDown({
    param($s, $e)
    switch ($e.Key) {
        'Space' { Toggle-Run; $e.Handled = $true }
        'R' { Set-Total $state.Total.TotalMinutes }
        'F11' { Toggle-Full }
        'Escape' { if ($win.WindowStyle -eq 'None') { Toggle-Full } }
        'T' { $ui.OnTop.IsChecked = -not $ui.OnTop.IsChecked }
    }
})

$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(200)
$timer.Add_Tick({
    if (-not $state.Running) { return }
    $state.Left = $state.EndAt - [DateTime]::Now
    if ($state.Left -le [TimeSpan]::Zero) {
        $state.Left = [TimeSpan]::Zero; $state.Running = $false; $state.Done = $true
        Show-Time
        try { [System.Media.SystemSounds]::Exclamation.Play() } catch { }
        $win.Activate() | Out-Null
        return
    }
    Show-Time
})
$timer.Start()
$win.Add_ContentRendered({ Show-Time })
[void]$win.ShowDialog()
