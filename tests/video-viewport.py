"""Exercise actual injected player scripts with a letterboxed screen-capture fixture."""
import json
import sys
from pathlib import Path
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parent.parent
source = (root / 'windows/LanMirror/MainForm.cs').read_text(encoding='utf-8-sig')
marker = 'AddScriptToExecuteOnDocumentCreatedAsync("""'
pointer = source.split(marker, 1)[1].split('""");', 1)[0]
layout_file = root / 'windows/LanMirror/DisplayLayout.js'
layout = layout_file.read_text(encoding='utf-8-sig') if layout_file.exists() else ''
stub = """window.commands=[]; window.hostListeners=[];
window.chrome={webview:{postMessage:c=>window.commands.push(c),addEventListener:(n,f)=>window.hostListeners.push(f)}};
window.screenSize=(width,height)=>window.hostListeners.forEach(f=>f({data:{action:'screen',width,height}}));"""
html = """<style>html,body{margin:0;width:100%;height:100%;background:black}
video{position:absolute;left:0;top:0;width:100%;height:100%;object-fit:contain}</style>
<video muted autoplay></video><script>
const canvas=document.createElement('canvas'); canvas.width=576;canvas.height=1280;
const context=canvas.getContext('2d');context.fillRect(0,0,576,1280);
document.querySelector('video').srcObject=canvas.captureStream(5);
</script>"""
results = []
with sync_playwright() as p:
    browser = p.chromium.launch(executable_path='C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
                               headless=True, args=['--autoplay-policy=no-user-gesture-required'])
    page = browser.new_page(viewport={'width':780,'height':620})
    page.add_init_script(stub + '\n' + pointer + '\n' + layout)
    from urllib.parse import quote
    for encoded in [(576,1280),(1280,1280)]:
        fixture=html.replace('canvas.width=576;canvas.height=1280', 'canvas.width=%d;canvas.height=%d'%encoded)
        page.goto('data:text/html,' + quote(fixture))
        page.wait_for_function('document.querySelector("video").videoWidth===%d'%encoded[0])
        for width,height,viewport in [(2400,1088,(780,620)),(1088,2400,(780,620)),(2400,1088,(519,471)),(1088,2400,(1169,671)),(1088,2400,(1920,1036)),(2400,1088,(1920,1036)),(1088,2400,(780,620))]:
            page.set_viewport_size({'width':viewport[0],'height':viewport[1]})
            page.evaluate('s=>window.screenSize(s[0],s[1])',[width,height])
            geometry = page.evaluate("""([sw,sh])=>{
              const v=document.querySelector('video'),r=v.getBoundingClientRect();
              const cover=getComputedStyle(v).objectFit==='cover';
              const scale=(cover?Math.max:Math.min)(r.width/v.videoWidth,r.height/v.videoHeight);
              const captured=Math.min(v.videoWidth/sw,v.videoHeight/sh);
              return {left:r.left,top:r.top,width:r.width,height:r.height,phoneWidth:sw*captured*scale,phoneHeight:sh*captured*scale};
            }""",[width,height])
            scale=min(viewport[0]/width,viewport[1]/height)
            full=abs(geometry['phoneWidth']-width*scale)<1 and abs(geometry['phoneHeight']-height*scale)<1
            points=[]
            for x,y in [(0.5,0.05),(0.9,0.9)]:
                page.mouse.click(geometry['left']+geometry['width']*x,geometry['top']+geometry['height']*y)
                command=page.evaluate("window.commands.filter(c=>c.action==='down').slice(-1)[0]")
                capture=min(encoded[0]/width,encoded[1]/height)
                px=(command['x']*encoded[0]-(encoded[0]-width*capture)/2)/capture/width if command else -1
                py=(command['y']*encoded[1]-(encoded[1]-height*capture)/2)/capture/height if command else -1
                points.append(abs(px-x)<0.01 and abs(py-y)<0.01)
            result={'encoded':encoded,'screen':[width,height],'viewport':viewport,'geometry':geometry,'fillsAvailableSpace':full,'touchMapsToPhone':all(points)}
            results.append(result)
            print(('PASS' if full and all(points) else 'FAIL')+': '+json.dumps(result))
    browser.close()
output = root / (sys.argv[1] if len(sys.argv)>1 else 'artifacts/video-viewport.json')
output.write_text(json.dumps(results,indent=2),encoding='utf-8')
raise SystemExit(0 if all(r['fillsAvailableSpace'] and r['touchMapsToPhone'] for r in results) else 1)
