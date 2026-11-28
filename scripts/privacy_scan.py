"""Heuristic source-manifest privacy check. Prints locations/types only, not values."""
from pathlib import Path
import re, sys
root=Path(__file__).resolve().parents[1]
manifest=root/'PUBLIC_MANIFEST.txt'
patterns={'personal_windows_path':r'(?i)[A-Z]:[\\/]Users[\\/](?!Public|<)[^\\/\s]+', 'literal_mac':r'(?i)(?:[0-9a-f]{2}:){5}[0-9a-f]{2}', 'private_station_link':r'(?i)deviceId=\d{8,}', 'secret_literal':r'(?i)(?:secret|password|local_key)\s*[:=]\s*["\'][^"\']{12,}["\']'}
findings=[]
for name in manifest.read_text().splitlines():
 p=root/name
 if not p.is_file():findings.append((name,'missing'));continue
 if p.suffix not in {'.cs','.ps1','.py','.md','.json','.cjs','.mjs','.yml','.txt'}:continue
 if name=='scripts/privacy_scan.py':continue
 text=p.read_text(encoding='utf-8-sig')
 for kind,pattern in patterns.items():
  for match in re.finditer(pattern,text):
   if kind=='literal_mac' and match.group().lower()=='00:00:00:00:00:00':continue
   findings.append((name,kind))
for name,kind in findings: print(name+': '+kind)
print('Manifest files:',len(manifest.read_text().splitlines()),'findings:',len(findings))
sys.exit(bool(findings))
