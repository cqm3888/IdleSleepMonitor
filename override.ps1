powercfg /requestsoverride DRIVER "Realtek High Definition Audio" SYSTEM
powercfg /requestsoverride PROCESS lghub_agent.exe AWAYMODE EXECUTION SYSTEM
powercfg /requestsoverride PROCESS Antigravity.exe EXECUTION
powercfg /requestsoverride | Out-File .\power_override.txt -Encoding UTF8
