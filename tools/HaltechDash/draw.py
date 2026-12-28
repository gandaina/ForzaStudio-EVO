# Version 4 (19/12/2026): units for the rpm-made oil and water numbers, SHIFT strip.
# Haltech iC-7 page, third version (17/12/2026): laid out on the photo of the real unit, calibrated on the first in-game screenshot.
# Units: 800x480 screen (1 = 4/3 page units, 1.875 = one game pixel). 1 texel = 1.25 page units. The game darkens the page (about v^1.75), so every colour goes through comp().
import sys, math, os
from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageChops
out=sys.argv[1]; red=7; Q=4; S=64/15; W,H=1024*Q,512*Q; Y=(250,218,20); R=(222,26,34); BK=(6,6,7); LAB=(236,236,236); GE=1/1.6
X=lambda x: round(W/2+(x-400)*S); V=lambda y: round(y*S); s=lambda v: round(v*S)
def font(px,style=b'Bold Condensed',f='bahnschrift.ttf'):
    t=ImageFont.truetype('C:/Windows/Fonts/'+f,s(px))
    if f[0]=='b': t.set_variation_by_name(style)
    return t
def vgrad(w,h,stops):
    im=Image.new('RGB',(1,h))
    for y in range(h):
        t=y/max(1,h-1)
        for (a,ca),(b,cb) in zip(stops,stops[1:]):
            if a<=t<=b: k=(t-a)/(b-a or 1); im.putpixel((0,y),tuple(int(ca[i]+(cb[i]-ca[i])*k) for i in range(3))); break
    return im.resize((w,h))
grey=lambda *v: [(t,(g,g,g+2)) for t,g in v]
small=lambda im: im.resize((im.width//Q,im.height//Q),Image.BOX)
lut=[round(255*(v/255)**GE) for v in range(256)]
def save(im,name):
    if im.mode=='RGBA': c=im.split(); im=Image.merge('RGBA',[k.point(lut) for k in c[:3]]+[c[3]])
    else: im=im.point(lut*3)
    im.convert('RGBA').save(os.path.join(out,name+'.png')); print(name,im.size)
bg=Image.new('RGB',(W,H),BK); d=ImageDraw.Draw(bg); PH=101.25; row=lambda i: 20.625+112.5*i; CX,CY=X(400),V(240); RO,RI,BZ=208*S,136*S,235*S
def pt(r,deg): a=math.radians(deg); return CX+r*math.cos(a), CY+r*math.sin(a)
ang=lambda k: 90+30*k
def box(r): return (CX-r,CY-r,CX+r,CY+r)
def lab(x,y,t,px,a='lm',c=LAB,st=b'Bold Condensed'): d.text((X(x),V(y)),t,font=font(px,st),fill=c,anchor=a)
def slots(dr,x0,yc,k,fill):                        # 12 thin bars, 32x94 texels, around the middle yc
    for n in range(12): dr.rectangle((x0*k,(yc-47+8*n)*k,(x0+32)*k-1,(yc-47+8*n+6)*k-1),fill=fill)
mid=lambda i: 76+120*i; BL,BR=92,900               # bars: left edge in texels, left and right column
# panels
g=vgrad(X(794)-X(6),s(PH),grey((0,62),(.1,74),(.46,50),(.5,28),(.9,34),(1,48)))
for i in range(4):
    y=V(row(i)); bg.paste(g,(X(6),y)); d.line((X(6),y,X(794),y),fill=(112,112,116),width=Q); slots(d,BL,mid(i),Q,(58,50,10))
    if i==0: slots(d,BR,mid(i),Q,(58,50,10))
panel=bg.crop(((BL-16)*Q,(mid(0)-64)*Q,(BL+48)*Q,(mid(0)+64)*Q))
LX=52
for i,(t,u,ux) in enumerate((('BOOST PRESSURE','BAR',140),('FUEL LEVEL','%',140))): lab(LX,row(i)+82,t,20); d.text((X(ux),V(row(i)+59)),u,font=font(26),fill=Y,anchor='ls')
for i,a,b in ((2,'BAR','OIL PRESSURE'),(3,'°C','OIL TEMP')): d.text((X(130),V(row(i)+59)),a,font=font(26),fill=Y,anchor='ls'); lab(LX,row(i)+82,b,20)
RX=748; d.text((X(RX),V(row(0)+59)),'°C',font=font(26),fill=Y,anchor='rs'); lab(RX,row(0)+82,'WATER TEMP',20,'rm')
lab(786,row(1)+82,'LAP TIME',20,'rm'); lab(786,row(2)+82,'BEST LAP',20,'rm'); lab(676,row(3)+82,'POSITION',20,'mm'); lab(758,row(3)+82,'LAP',20,'mm')
# bezel ring with its shadow on the panels
sh=Image.new('L',(W,H),0); ImageDraw.Draw(sh).ellipse(box(BZ+9*S),fill=235); bg.paste((4,4,5),mask=sh.filter(ImageFilter.GaussianBlur(7*S)))
m=Image.new('L',(W,H),0); ImageDraw.Draw(m).ellipse(box(BZ),fill=255); bg.paste(vgrad(W,H,grey((0,120),(.2,92),(.5,40),(.8,56),(1,84))),mask=m)
m=Image.new('L',(W,H),0); ImageDraw.Draw(m).ellipse(box(BZ-5*S),fill=255); bg.paste(vgrad(W,H,grey((0,40),(.5,24),(1,58))),mask=m)
d.ellipse(box(RO+3*S),fill=BK)
# coloured ring
ring=Image.new('RGB',(W,H)); rd=ImageDraw.Draw(ring); rd.pieslice(box(RO),ang(0),ang(red),fill=Y); rd.pieslice(box(RO),ang(red),ang(9),fill=R)
m=Image.new('L',(W,H),0); md=ImageDraw.Draw(m); md.pieslice(box(RO),ang(0),ang(9),fill=255); md.ellipse(box(RI),fill=0)
bg.paste(ImageChops.multiply(ring,vgrad(W,H,[(0,(226,226,226)),(.4,(255,255,255)),(1,(236,236,236))])),mask=m)
for k in range(91):                                # fine scale, every 100 rpm; half and whole thousands longer
    a=ang(k/10); big=k%10==0; half=k%5==0
    if big: d.polygon([pt(RO+S,a-2.6),pt(RO+S,a+2.6),pt(RO-19*S,a)],fill=(10,10,10))
    else: d.line((*pt(RO,a),*pt(RO-(13 if half else 6)*S,a)),fill=(10,10,10),width=s(2.6 if half else 1.3))
d.arc(box(RO+S),ang(0),ang(9),fill=(10,10,10),width=s(2))
for k in range(10):
    off=9 if k==0 else -9 if k==9 else 6 if k==red else 0; d.text(pt(165*S,ang(k)+off),str(k),font=font(47,b'SemiBold SemiCondensed'),fill=(255,255,255) if k>=red else (12,12,12),anchor='mm')
# inner disc
m=Image.new('L',(W,H),0); ImageDraw.Draw(m).ellipse(box(RI),fill=255); bg.paste(vgrad(W,H,grey((0,14),(.3,30),(.5,20),(.75,10),(1,8))),mask=m); d.ellipse(box(RI),outline=BK,width=s(4))
d.arc(box(125*S),ang(0),ang(red),fill=Y,width=s(3.4)); d.arc(box(125*S),ang(red),ang(9),fill=R,width=s(3.4))
# iC-7 badge and the word mark
bx,by=X(400),V(146); d.rounded_rectangle((bx-s(19),by-s(13),bx+s(19),by+s(13)),radius=s(5),outline=(215,215,215),width=s(2.2)); d.text((bx,by),'iC-7',font=font(20,b'Bold SemiCondensed'),fill=(230,230,230),anchor='mm')
f=font(58,f='seguibli.ttf'); tw=int(f.getlength('Haltech'))+s(40); L=Image.new('RGBA',(tw,s(90)),(0,0,0,0)); ld=ImageDraw.Draw(L); c=(tw//2,s(45))
ld.text(c,'Haltech',font=f,fill=(255,255,255),anchor='mm',stroke_width=s(5.4),stroke_fill=(238,238,238)); ld.text(c,'Haltech',font=f,fill=Y,anchor='mm',stroke_width=s(3.2),stroke_fill=(8,8,8)); ld.text(c,'Haltech',font=f,fill=Y,anchor='mm')
k=196*S/tw; L=L.resize((round(tw*k),round(L.height*k*1.12)),Image.LANCZOS); bg.paste(L,(CX-L.width//2,V(194)-L.height//2),L)
d.text((X(400),V(304-78)),'',font=font(10))
# warning lights: 6 symbols, 34x26 units each, two rows; drawn white on a mask so the lit ones can be textures of their own
def icon(name):
    z=8; a=Image.new('L',(64*z,48*z),0); q=ImageDraw.Draw(a); w=3*z; P=lambda *v: [(x*z,y*z) for x,y in v]; F=ImageFont.truetype('C:/Windows/Fonts/bahnschrift.ttf',19*z); F.set_variation_by_name(b'Bold')
    if name=='tcs':
        q.polygon(P((16,20),(21,8),(43,8),(48,20),(48,29),(16,29)),fill=255); q.polygon(P((22,18),(25,11.5),(39,11.5),(42,18)),fill=0); q.ellipse((19*z,21*z,24*z,26*z),fill=0); q.ellipse((40*z,21*z,45*z,26*z),fill=0)
        for x in (19,39): q.line(P((x+3,32),(x-2,36),(x+6,40),(x+1,45)),fill=255,width=w)
    if name=='battery': q.rounded_rectangle((11*z,14*z,53*z,41*z),3*z,outline=255,width=w); q.rectangle((17*z,8*z,25*z,14*z),fill=255); q.rectangle((39*z,8*z,47*z,14*z),fill=255); q.line(P((17,27),(26,27)),fill=255,width=w); q.line(P((38,27),(47,27)),fill=255,width=w); q.line(P((42.5,22.5),(42.5,31.5)),fill=255,width=w)
    if name=='stm': q.polygon(P((32,5),(54,43),(10,43)),fill=255); q.polygon(P((32,12),(48,39.5),(16,39.5)),fill=0); q.rectangle((30*z,19*z,34*z,31*z),fill=255); q.ellipse((29.6*z,33*z,34.4*z,37.6*z),fill=255)
    if name=='oil': q.polygon(P((10,20),(17,20),(19,24),(40,24),(54,15),(56,18),(44,38),(18,38),(16,28),(10,25)),fill=255); q.rectangle((26*z,15*z,34*z,24*z),fill=255); q.rectangle((21*z,13*z,39*z,17*z),fill=255); q.ellipse((55*z,24*z,60*z,31*z),fill=255)
    if name=='abs': q.ellipse((13*z,5*z,51*z,43*z),outline=255,width=w); q.text((32*z,24*z),'ABS',font=F,fill=255,anchor='mm'); q.arc((5*z,1*z,59*z,47*z),140,220,fill=255,width=w); q.arc((5*z,1*z,59*z,47*z),-40,40,fill=255,width=w)
    if name=='engine': q.polygon(P((16,16),(27,16),(27,12),(22,12),(22,8),(40,8),(40,12),(35,12),(35,16),(43,16),(48,21),(52,21),(52,17),(57,17),(57,36),(52,36),(52,32),(48,32),(48,39),(28,39),(22,33),(16,33)),fill=255); q.rectangle((7*z,17*z,11*z,33*z),fill=255); q.rectangle((7*z,23*z,17*z,27*z),fill=255)
    return a
ICONS={'tcs':(309,272),'battery':(349,272),'stm':(385,272),'oil':(322,308),'abs':(364,308)}
def put(name,col,target,ux,uy,w):                  # the mask at w units wide, middle at ux, uy
    a=icon(name); a=a.resize((s(w),s(w*48/64)),Image.LANCZOS); target.paste(col,(X(ux)-a.width//2,V(uy)-a.height//2),a)
for n,(x,y) in ICONS.items(): put(n,(74,74,77),bg,x,y,36)
d.text((X(372),V(338)),'RPM x1000',font=font(17),fill=(150,150,152),anchor='mm')
# data box: the free quarter of the dial
bm=Image.new('L',(W,H),0); bd=ImageDraw.Draw(bm); bd.ellipse(box(RO+S),fill=255); q=Image.new('L',(W,H),0); ImageDraw.Draw(q).rectangle((X(408),V(250),W,H),fill=255); bm=ImageChops.multiply(bm,q)
bp=vgrad(W,H,grey((0,60),(V(250)/H,96),(V(345)/H,52),(V(352)/H,74),(1,40))); bg.paste(bp,mask=bm); d.line((X(408),V(250),X(408),V(447)),fill=(140,140,144),width=s(2)); d.line((X(408),V(250),X(608),V(250)),fill=(140,140,144),width=s(2)); d.line((X(408),V(348),X(577),V(348)),fill=(10,10,10),width=s(3)); d.line((X(462),V(256),X(462),V(343)),fill=(16,16,16),width=s(3))
for t,x,y,a in (('GEAR',435,334,'mm'),('SPEED KPH',522,334,'mm'),('RPM',418,414,'lm')): d.text((X(x),V(y)),t,font=font(19),fill=LAB,anchor=a)
B=small(bg); save(B,'srz98_background')
hub=Image.new('L',(W,H),0); ImageDraw.Draw(hub).ellipse(box(15*S),fill=255); al=ImageChops.subtract(bm,hub)
c=B.crop((512,256,768,512)).convert('RGBA'); c.putalpha(small(al).crop((512,256,768,512))); save(c,'srz98_databox')
ma=Image.new('L',(64,128),0); mm=ImageDraw.Draw(ma); mm.rectangle((12,14,51,113),fill=255); slots(mm,16,64,1,0); seg=small(panel).convert('RGBA'); px=seg.load()
for y in range(128):
    for x in range(14,50): px[x,y]=px[8,y]
seg.putalpha(ma); save(seg,'srz98_segments')
n=Image.new('RGBA',(512*Q,64*Q),(232,24,32,0)); nd=ImageDraw.Draw(n); cx,cy=256*Q,32*Q; u=lambda v: v*S
nd.polygon([(cx-u(34),cy-u(5)),(cx-u(34),cy+u(5)),(cx+u(186),cy+u(1.8)),(cx+u(186),cy-u(1.8))],fill=(236,26,34,255)); nd.ellipse((cx-u(13),cy-u(13),cx+u(13),cy+u(13)),fill=(214,20,28,255)); nd.ellipse((cx-u(5),cy-u(5),cx+u(5),cy+u(5)),fill=(120,8,12,255)); save(n.resize((512,64),Image.LANCZOS),'srz98_needle')
def lit(name,col):
    t=Image.new('RGB',(W,H),col); a=Image.new('L',(64*Q,32*Q),0); k=icon(name); k=k.resize((s(36),s(27)),Image.LANCZOS); a.paste(k,(32*Q-k.width//2,16*Q-k.height//2)); im=Image.new('RGB',(64,32),col); im.putalpha(small(a)); save(im,'srz98_'+name)
lit('abs',(255,176,20)); lit('tcs',(255,176,20)); lit('stm',(255,176,20))
text=Image.new('L',(32*Q,32*Q),0); ImageDraw.Draw(text).text((16*Q,16*Q),'/',font=font(34),fill=255,anchor='mm'); im=Image.new('RGB',(32,32),Y); im.putalpha(small(text)); save(im,'srz98_slash')
sg=Image.new('RGB',(1024*Q,64*Q),(214,14,22)); sd=ImageDraw.Draw(sg); sd.text((512*Q,32*Q),'SHIFT',font=font(54),fill=(255,255,255),anchor='mm'); save(small(sg),'srz98_shift')
# shift lights: rounded leds of the strip
for nm,c in (('green',(30,226,60)),('amber',(255,190,20)),('red',(255,34,34))):
    for on in (0,1):
        a=Image.new('L',(64*Q,64*Q),0); ad=ImageDraw.Draw(a); r=lambda gx,gy: (32*Q-gx*Q,32*Q-gy*Q,32*Q+gx*Q,32*Q+gy*Q)
        if on: ad.rounded_rectangle(r(25,13),10*Q,fill=150); a=a.filter(ImageFilter.GaussianBlur(4*Q)); ad=ImageDraw.Draw(a)
        ad.rounded_rectangle(r(21,9),5*Q,fill=255); im=Image.new('RGB',(64,64),c if on else tuple(10+v//9 for v in c))
        if on: hi=Image.new('L',(64*Q,64*Q),0); ImageDraw.Draw(hi).rounded_rectangle(r(13,4),4*Q,fill=190); im.paste((255,255,255),mask=small(hi.filter(ImageFilter.GaussianBlur(3*Q))))
        im.putalpha(small(a)); save(im,'srz98_light_%s_%s'%(nm,'on' if on else 'off'))
