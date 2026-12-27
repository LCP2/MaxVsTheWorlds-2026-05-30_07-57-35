# MV-1684: per-device feasibility of PylonPlacementRules in the device's own area (straight-line >=10 m lower bound; walls 2.9 m, cover 1.6 m, sludge, own-device rule). Run from Assets/_Project/Resources/Worlds.
import json,math
def devs_of(c):
    devs=[]
    for a in c['areas']:
        sh=a.get('sheds') or ([a['shed']] if a.get('shed') else [])
        if a.get('hasShed') or a.get('sheds'):
            n=len(sh)
            for i,d in enumerate(sh): devs.append((f"{a['id']}_shed" if n<=1 else f"{a['id']}_shed{i+1}",a,d['x'],d['z']))
        for d in a.get('replicators',[]): devs.append((d['id'],a,d['x'],d['z']))
        for d in a.get('cradles',[]): devs.append((d['id'],a,d['x'],d['z']))
    return devs
def cands(a,dx,dz,did,devs,own_rule):
    o=a['origin'];s=a['size']
    cov=[(cv['x']-cv['width']/2,cv['x']+cv['width']/2,cv['z']-cv['depth']/2,cv['z']+cv['depth']/2) for cv in a.get('cover',[])]
    sl=[(o['x']+q['x'],o['x']+q['x']+q['w'],o['z']+q['z'],o['z']+q['z']+q['d']) for q in a.get('sludge',[])]
    out=[]
    x=o['x']+2.9
    while x<=o['x']+s['w']-2.9+1e-6:
        z=o['z']+2.9
        while z<=o['z']+s['d']-2.9+1e-6:
            od=math.hypot(x-dx,z-dz)
            ok=od>=10
            if ok:
                for (x0,x1,z0,z1) in cov:
                    if math.hypot(max(0,x0-(x+1.3),(x-1.3)-x1),max(0,z0-(z+1.3),(z-1.3)-z1))<1.6: ok=False;break
            if ok:
                for (x0,x1,z0,z1) in sl:
                    if x+1.3>x0 and x-1.3<x1 and z+1.3>z0 and z-1.3<z1: ok=False;break
            if ok and own_rule:
                for (i2,a2,x2,z2) in devs:
                    if i2!=did and math.hypot(x-x2,z-z2)<od: ok=False;break
            if ok: out.append((x,z))
            z+=.5
        x+=.5
    return out
for w in ['world1','world2','reef','mothership']:
    c=json.load(open(w+'_config.json',encoding='utf-8'));devs=devs_of(c)
    z1=[d[0] for d in devs if not cands(d[1],d[2],d[3],d[0],devs,False)]
    z2=[d[0] for d in devs if not cands(d[1],d[2],d[3],d[0],devs,True)]
    print(w,len(devs),'no spot (walls+cover+sludge+10m):',len(z1),z1,'| plus own-device rule:',len(z2),z2)
