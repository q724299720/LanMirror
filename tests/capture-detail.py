"""Check actual effective screen pixels, including padding in the encoded canvas."""
import json
import sys
import urllib.request
from pathlib import Path

if len(sys.argv) > 2:
    saved = json.loads(Path(sys.argv[2]).read_text(encoding='utf-8'))
    info = {'playback':saved['nativePlayback'], 'screenWidth':saved['screenSize'][0], 'screenHeight':saved['screenSize'][1]}
else:
    with urllib.request.urlopen('http://127.0.0.1:8787/api/info', timeout=4) as response:
        info = json.load(response)
stats = info['playback']['stats']
width, height = info['screenWidth'], info['screenHeight']
scale = min(stats['videoWidth'] / width, stats['videoHeight'] / height)
effective = [round(width * scale, 2), round(height * scale, 2)]
passed = max(effective) >= 1264
result = {'screen':[width,height], 'encoded':[stats['videoWidth'],stats['videoHeight']],
          'effectivePixels':effective, 'desktopDisplay':[stats['displayWidth'],stats['displayHeight']],
          'fps':stats['framesPerSecond'], 'passed':passed}
Path(sys.argv[1]).write_text(json.dumps(result,indent=2), encoding='utf-8')
print(('PASS' if passed else 'FAIL') + ': ' + json.dumps(result))
raise SystemExit(0 if passed else 1)
