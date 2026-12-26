$ErrorActionPreference = "Stop"

function Replace-InFile {
    param([string]$File, [string]$Pattern, [string]$Replacement)
    $content = Get-Content $File -Raw
    $newContent = $content -replace $Pattern, $Replacement
    Set-Content -Path $File -Value $newContent -Encoding UTF8
}

# 1. Update BackupSettingsView.xaml (App & Online)
foreach ($dir in @("POSAI.App", "POSAI.Online")) {
    $file = "d:\POSAI MEDICAL SOFTWARE\$dir\Views\BackupSettingsView.xaml"
    Replace-InFile $file "AI Settings \(Grok &amp; Mistral\)" "AI Settings (Mistral)"
    
    # Remove the Grok text block and textbox
    $content = Get-Content $file -Raw
    $content = $content -replace '(?s)<TextBlock Text="Out-of-Stock Alternatives \(Grok\)".*?GrokApiKey.*?Margin="0,2,0,0"/>', ''
    $content = $content -replace 'OCR &amp; Vision \(Mistral\)', 'API Configuration'
    Set-Content -Path $file -Value $content -Encoding UTF8
}

# 2. Update BillingCounterView.xaml (App & Online)
foreach ($dir in @("POSAI.App", "POSAI.Online")) {
    $file = "d:\POSAI MEDICAL SOFTWARE\$dir\Views\BillingCounterView.xaml"
    Replace-InFile $file "AI Clinical Advisory \(Cerebras\)" "AI Clinical Advisory (Mistral)"
    Replace-InFile $file "AI Clinical Advisory \(Grok\)" "AI Clinical Advisory (Mistral)"
}

# 3. Update BillingCounterViewModel.cs (App & Online)
foreach ($dir in @("POSAI.App", "POSAI.Online")) {
    $file = "d:\POSAI MEDICAL SOFTWARE\$dir\ViewModels\BillingCounterViewModel.cs"
    Replace-InFile $file "using POSAI.Services.Grok;" ""
    Replace-InFile $file "IGrokClient" "IMistralClient"
    Replace-InFile $file "grokClient" "mistralClient"
    Replace-InFile $file "_grokClient" "_mistralClient"
    Replace-InFile $file "IMistralOcrClient" "IMistralClient"
    Replace-InFile $file "_mistralOcrClient" "_mistralClient"
    Replace-InFile $file "mistralOcrClient" "mistralClient"
    
    # The constructor will now have two IMistralClient parameters which will cause a build error.
    # We must manually fix the constructor. Let's do that via regex.
    $content = Get-Content $file -Raw
    $content = $content -replace 'IMistralClient mistralClient,\s*IMistralClient mistralClient', 'IMistralClient mistralClient'
    $content = $content -replace '(_mistralClient\s*=\s*mistralClient;\s*)+', '_mistralClient = mistralClient;'
    Set-Content -Path $file -Value $content -Encoding UTF8
}

# 4. Update AiAssistantViewModel.cs (App & Online)
foreach ($dir in @("POSAI.App", "POSAI.Online")) {
    $file = "d:\POSAI MEDICAL SOFTWARE\$dir\ViewModels\AiAssistantViewModel.cs"
    Replace-InFile $file "using POSAI.Services.Grok;" ""
    Replace-InFile $file "IGrokClient" "IMistralClient"
    Replace-InFile $file "grokClient" "mistralClient"
    Replace-InFile $file "_grokClient" "_mistralClient"
    Replace-InFile $file "IMistralOcrClient" "IMistralClient"
    Replace-InFile $file "_mistralOcrClient" "_mistralClient"
    Replace-InFile $file "mistralOcrClient" "mistralClient"
    
    $content = Get-Content $file -Raw
    $content = $content -replace 'IMistralClient mistralClient,\s*IMistralClient mistralClient', 'IMistralClient mistralClient'
    $content = $content -replace '(_mistralClient\s*=\s*mistralClient;\s*)+', '_mistralClient = mistralClient;'
    Set-Content -Path $file -Value $content -Encoding UTF8
}

# 5. Update App.xaml.cs (App & Online)
foreach ($dir in @("POSAI.App", "POSAI.Online")) {
    $file = "d:\POSAI MEDICAL SOFTWARE\$dir\App.xaml.cs"
    Replace-InFile $file "using POSAI.Services.Grok;" ""
    Replace-InFile $file "s.AddSingleton<IGrokClient, GrokClient>\(\);" ""
    Replace-InFile $file "s.AddSingleton<IMistralOcrClient, MistralOcrClient>\(\);" "s.AddSingleton<IMistralClient, MistralClient>();"
}

# 6. Delete Grok Folder and Old Mistral Ocr Client
Remove-Item "d:\POSAI MEDICAL SOFTWARE\POSAI.Services\Grok" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "d:\POSAI MEDICAL SOFTWARE\POSAI.Services\Mistral\IMistralOcrClient.cs" -Force -ErrorAction SilentlyContinue
Remove-Item "d:\POSAI MEDICAL SOFTWARE\POSAI.Services\Mistral\MistralOcrClient.cs" -Force -ErrorAction SilentlyContinue
