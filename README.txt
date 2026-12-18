MultiPingMonitor 0.1.2 - weekend test source

BUILD (Windows, .NET 8 SDK):
  dotnet restore
  dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o publish
Copy the ENTIRE publish folder to a writable directory. Start MultiPingMonitor.exe.
Do not publish as a single file. App-owned config and logs stay beside the EXE.

CHANGES FROM 0.1.1:
- Each logged ping is appended both to Logs/ping.csv and to Logs/Hosts/<SHA256>.csv.
  SHA256 filenames avoid invalid Windows path characters and long DNS names.
  Host names are also present as readable text inside each CSV.
- Logs/avbrott.csv remains the shared completed-outage log.
- Two extra columns: most recent completed outage and cumulative downtime.
- Import and settings are on separate rows to reduce clipping.
- Online rows green, isolated failures yellow, offline red.

NOTES FOR WEEKEND TEST:
- Test with a few hosts first. Log mode 'Alla' generates a lot of data.
  At 30 hosts/second it writes 2 CSV records per ping, approximately 5.2 million
  records/day combined. Check free disk space. No log rotation or retention yet.
- Stop monitoring before closing; do not modify files in Logs during the run.
- The outage CSV records completed outages only; an ongoing outage is visible in UI.
- Statistics are in memory and reset when the program is restarted.
- Program code does not intentionally use TEMP or AppData, but Windows/.NET
  operations may still access those locations. Verify with Process Monitor.
- This is an uncompiled, untested source release: .NET SDK is not available here.
