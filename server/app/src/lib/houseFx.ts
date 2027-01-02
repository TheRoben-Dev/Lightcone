// What people throw in a watch party, in the manner of a drawn film: ink lines, flat tones, 24 drawings a second.
// Drawn on the graphics card (WebGL 2): shapes sculpted once into a sheet, liquid, fire, letters, glass.
// Times are seconds, places are in points of the canvas, and `u` is what one point of a 720 high picture is here.
const TAU = Math.PI * 2;
export const clamp = (v: number, a = 0, b = 1) => Math.max(a, Math.min(b, v));
export const soft = (v: number) => { v = clamp(v); return v * v * (3 - 2 * v); };
const mix = (a: number, b: number, t: number) => a + (b - a) * t;
export function chances(seed: number) {
  let a = seed >>> 0;
  const next = () => { a = (a + 0x6d2b79f5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
  return (lo = 0, hi = 1) => lo + next() * (hi - lo);
}
type Rnd = ReturnType<typeof chances>;

const HEAD = `#version 300 es
precision highp float;precision highp int;
float h1(float n){return fract(sin(n*127.1)*43758.5453);}
float h2(vec2 p){vec3 q=fract(vec3(p.xyx)*.1031);q+=dot(q,q.yzx+33.33);return fract((q.x+q.y)*q.z);}
float h3(vec3 p){p=fract(p*.1031);p+=dot(p,p.zyx+31.32);return fract((p.x+p.y)*p.z);}
float n2(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.-2.*f);return mix(mix(h2(i),h2(i+vec2(1,0)),f.x),mix(h2(i+vec2(0,1)),h2(i+1.),f.x),f.y);}
float n3(vec3 p){vec3 i=floor(p),f=fract(p);f=f*f*(3.-2.*f);return mix(mix(mix(h3(i),h3(i+vec3(1,0,0)),f.x),mix(h3(i+vec3(0,1,0)),h3(i+vec3(1,1,0)),f.x),f.y),mix(mix(h3(i+vec3(0,0,1)),h3(i+vec3(1,0,1)),f.x),mix(h3(i+vec3(0,1,1)),h3(i+1.),f.x),f.y),f.z);}
float fbm(vec2 p){float s=0.,a=.5;for(int i=0;i<4;i++){s+=a*n2(p);p=p*2.03+17.;a*=.5;}return s;}
`;
const FULL = `#version 300 es
out vec2 uv;void main(){vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);uv=p;gl_Position=vec4(p*2.-1.,0,1);}`;

// ---- shapes, sculpted once into a sheet of turning frames: colour in one picture, surface direction in the other
const SCULPT = HEAD + `in vec2 uv;layout(location=0) out vec4 A;layout(location=1) out vec4 B;
float smin(float a,float b,float k){float h=max(k-abs(a-b),0.)/k;return min(a,b)-h*h*k*.25;}
mat3 rot(vec3 a,float t){float c=cos(t),s=sin(t);a=normalize(a);return mat3(c+a.x*a.x*(1.-c),a.x*a.y*(1.-c)+a.z*s,a.x*a.z*(1.-c)-a.y*s,a.x*a.y*(1.-c)-a.z*s,c+a.y*a.y*(1.-c),a.y*a.z*(1.-c)+a.x*s,a.x*a.z*(1.-c)+a.y*s,a.y*a.z*(1.-c)-a.x*s,c+a.z*a.z*(1.-c));}
uniform int second;int kind;float id;
const float MASK_S=1.;
vec2 tomato(vec3 p){float an=atan(p.z,p.x),r=length(p.xz);
 float lobes=.045*cos(an*5.+.6)+.022*cos(an*3.+2.);
 float top=smoothstep(-.1,.8,p.y);
 float d=length(p*vec3(1.,1.16,1.))-(.74+lobes*(.35+top));
 d=max(d,-(length((p-vec3(0,.84,0))*vec3(1.,1.25,1.))-.2))*.82;d=smin(d,length(p*vec3(1.,1.16,1.))-.68,.12);
 vec2 res=vec2(d,0.);
 // The crown: six leaves that lift and curl, and the stem.
 float s=TAU6/1.;float a=an+.25*sin(r*5.);float k=floor(a/s+.5);a-=k*s;
 float len=.62+.14*h1(k+3.);float w=.15*sin(3.1416*clamp(r/len*.93+.07,0.,1.))*(1.-.35*r/len);
 float y=.655-.42*r*r+.34*pow(clamp(r/len-.45,0.,1.),1.6)*(.5+h1(k))+.02*sin(r*30.)*.3;
 vec3 q=vec3(a*r,p.y-y-.5*abs(a*r)*abs(a*r),r);
 float l=length(vec2(max(abs(q.x)-w,0.),max(abs(q.y)-.016,0.)))+max(r-len,0.)*.9-.014;
 if(l*.55<res.x)res=vec2(l*.55,1.);
 float st=length(vec2(length(p.xz-vec2(.16,.05)*clamp(p.y-.6,0.,.5))-.045-.02*smoothstep(.85,1.,p.y),max(abs(p.y-.78)-.17,0.)))-.02;
 if(st*.8<res.x)res=vec2(st*.8,1.);return res;}
vec2 corn(vec3 p){float d=1e3;float c=0.;
 vec3 w=p+.05*(vec3(n3(p*4.+id*9.),n3(p*4.+7.),n3(p*4.+15.))-.5);
 for(int i=0;i<6;i++){float f=float(i)+id*17.;vec3 o=normalize(vec3(h1(f)-.5,h1(f+5.)-.5,h1(f+9.)-.5))*(.36+.17*h1(f+2.));
  float r=.25+.17*h1(f+13.);d=smin(d,length(w-o)-r,.045);}
 d=smin(d,length(w)-.33,.1);
 d-=.02;
 float hull=length(p-vec3(.05,-.16,.30)*(.9+.1*id))-.13;
 return vec2(d*.72,0.);}
vec2 grain(vec3 p){float d=length(p*vec3(1.25,.95-.16*p.y,1.45))-.62;return vec2(d*.66,0.);}
vec2 chunk(vec3 p){float sh=abs(length(p-vec3(0,0,-.55))-.95)-.06;float lim=length(p.xy*vec2(1.,1.3))-.62+.22*(n2(p.xy*4.+id*9.)-.5);return vec2(max(sh,lim)*.7,p.z>.41?0.:1.);}
float cap(vec3 p,vec3 a,vec3 b,float r){vec3 k=b-a;float h=clamp(dot(p-a,k)/dot(k,k),0.,1.);return length(p-a-k*h)-r;}
// The two masks of the theatre. What is carved and painted follows from the place on the front.
float mouth(vec2 q){return id<.5?max(length((q-vec2(0,-.10))*vec2(.88,1.))-.50,q.y+.06-.42*q.x*q.x-.05):max(length((q-vec2(0,-.66))*vec2(.92,1.))-.34,-(q.y+.60+1.15*q.x*q.x)+.02);}
float eye(vec2 q){q.x=abs(q.x);if(id<.5){q-=vec2(.31,.16);float a=atan(q.x,q.y);return max(abs(length(q)-.17)-.048*(1.-.35*abs(a)),-q.y-.0);}
 q-=vec2(.31,.12);q=mat2(.94,-.34,.34,.94)*q;return max(abs(length(q-vec2(0,.13))-.19)-.046,q.y-.075);}
float brow(vec2 q){q.x=abs(q.x);if(id<.5){q-=vec2(.32,.30);return max(abs(length(q)-.24)-.030,-q.y+.10);}q-=vec2(.30,.42);q=mat2(.86,.51,-.51,.86)*q;return max(abs(q.y+.5*q.x*q.x)-.040,abs(q.x)-.20);}
vec2 mask(vec3 p){float k=1.-.34*smoothstep(-.05,-1.,p.y)+.05*smoothstep(.2,.8,p.y);vec3 q=p/vec3(.78*k,.98,.50);float d=(length(q)-1.)*.50;
 d=max(d,-(length((p-vec3(0,0,-.16))/vec3(.70*k,.90,.42))-1.)*.44);d=max(d,-p.z-.02);d=max(d,(p.y-.80-.22*abs(p.x))*.8);
 d-=.035*smoothstep(.10,.0,brow(p.xy))*step(0.,p.z);d-=.05*exp(-dot((p.xy-vec2(0,-.02))*vec2(5.,2.6),(p.xy-vec2(0,-.02))*vec2(5.,2.6)))*step(0.,p.z);
 d=max(d,-max(mouth(p.xy),.20-p.z));return vec2(d*.8,0.);}
vec2 rose(vec3 p){float d=9.;p.y-=.28;
 for(int i=0;i<15;i++){float f=float(i);float a=f*2.3999;float ra=.07+.036*f;float c=cos(a),s=sin(a);vec3 q=vec3(p.x*c-p.z*s,p.y,p.x*s+p.z*c);
  float open=f/15.;float y=q.y+.30;float R=ra*(.62+.62*smoothstep(-.1,.62,y)+.34*open*smoothstep(.42,.75,y));
  float ang=atan(q.x,q.z);float top=.66-.34*open-.16*ang*ang*(.6+open)+.02*sin(ang*9.+f);
  float sh=abs(length(q.xz)-R)-.014;sh=max(sh,y-top);sh=max(sh,-y+.02*f*.3);sh=max(sh,(abs(ang)-1.35)*ra);d=min(d,sh*.62);}
 d=min(d,(length((p+vec3(0,.28,0))*vec3(1.,1.3,1.))-.24)*.8);
 vec2 res=vec2(d,0.);vec3 w=p+vec3(.05*sin(p.y*3.),0,0);float st=cap(w,vec3(0,-.45,0),vec3(0,-1.28,0),.042);
 vec3 l=p-vec3(.24,-.84,.0);l.xy=mat2(.75,.66,-.66,.75)*l.xy;st=min(st,(length(l*vec3(1.,2.3,6.))-.27)*.16*1.);l=p-vec3(-.24,-.98,.0);l.xy=mat2(.75,-.66,.66,.75)*l.xy;st=min(st,(length(l*vec3(1.,2.3,6.))-.25)*.16);
 for(int i=0;i<5;i++){float a=float(i)*1.2566;vec3 q=p;q.xz=mat2(cos(a),sin(a),-sin(a),cos(a))*q.xz;q-=vec3(.22,-.38,0);q.xy=mat2(.8,-.6,.6,.8)*q.xy;st=min(st,(length(q*vec3(1.,5.,2.6))-.22)*.2);}
 if(st<res.x)res=vec2(st,1.);return res;}
vec2 bomb(vec3 p){vec2 res=vec2(length(p-vec3(0,-.16,0))-.64,0.);float n=max(length(p.xz)-.19,abs(p.y-.50)-.10)-.02;if(n<res.x)res=vec2(n,1.);
 float f=9.;vec3 a=vec3(0,.58,0);for(int i=1;i<7;i++){float t=float(i)/6.;vec3 b=vec3(.42*t*t,.58+.30*sin(t*2.1),.06*t);f=min(f,cap(p,a,b,.045));a=b;}if(f<res.x)res=vec2(f,2.);return res;}
vec2 torch(vec3 p){float l=p.y;float rr=.19+.15*smoothstep(.20,.46,l);float d=max(length(p.xz)-rr,abs(l+.06)-.80)*.8-.02;vec2 res=vec2(d,l>.40?1.:l<-.70?1.:0.);
 float b=max(length(p.xz)-.365,abs(l-.70)-.055)-.015;if(b<res.x)res=vec2(b,1.);float g=(length((p-vec3(0,.72,0))*vec3(1,2.4,1))-.32)*.4;if(g<res.x)res=vec2(g,2.);float k=length((p-vec3(0,.02,.20))*vec3(1,.55,1))-.085;if(k*.6<res.x)res=vec2(k*.6,3.);return res;}
vec2 map(vec3 p){return kind==4?mask(p):kind==5?rose(p):kind==6?bomb(p):kind==7?torch(p): kind==0?tomato(p):kind==1?corn(p):kind==2?grain(p):chunk(p);}
void main(){float G=second==1?4.:8.;vec2 g=uv*G;vec2 c=floor(g);vec2 q=(fract(g)*2.-1.)*1.14;float fr=c.x+c.y*G;float PEN=second==1?.040:.055;
 // 32 frames of tomato, three popcorns of 8, and 4 each of a kernel and a piece of skin.
 if(second==1){id=0.;if(fr<8.){kind=4;id=floor(fr/4.);}else if(fr<12.)kind=5;else if(fr<14.)kind=6;else kind=7;}
 else if(fr<32.){kind=0;id=0.;}else if(fr<56.){kind=1;id=floor((fr-32.)/8.);fr=mod(fr-32.,8.)*4.;}else if(fr<60.){kind=2;id=0.;fr=(fr-56.)*8.;}else{kind=3;id=fr-60.;fr=(fr-60.)*8.+3.;}
 mat3 R=rot(kind==0?vec3(.95,.22,.35):vec3(.7,.6+id*.3,.4),fr/32.*6.28318);if(kind==0)R=R*rot(vec3(1,0,0),-.7);
 float f4=mod(fr,4.);if(kind==4)R=rot(vec3(0,1,0),(f4-1.5)*.34)*rot(vec3(1,0,0),.10);if(kind==5){R=rot(vec3(1,0,0),.55+.22*f4)*rot(vec3(0,1,0),f4*1.7);q*=1.13;}if(kind==6)R=rot(vec3(0,0,1),f4*.16-.08);if(kind==7)R=rot(vec3(1,0,0),f4<2.5?.55:-.1);
 vec3 o=vec3(q,3.),d=vec3(0,0,-1);float t=1.6,tn=1.6;vec2 m=vec2(1);float near=9.;bool hit=false;
 for(int i=0;i<110;i++){m=map((o+d*t)*R);if(m.x<near){near=m.x;tn=t;}if(m.x<.0012){hit=true;break;}t+=m.x*.85;if(t>4.6)break;}
 float al=hit?1.:smoothstep(PEN+.007,PEN-.005,near);if(!hit&&al<=0.){A=vec4(0);B=vec4(0);return;}if(!hit)t=tn;bool ink=!hit;
 vec3 p=o+d*t;vec2 e=vec2(.004,0);
 #define M(v) map((v)*R).x
 vec3 n=normalize(vec3(M(p+e.xyy)-M(p-e.xyy),M(p+e.yxy)-M(p-e.yxy),M(p+e.yyx)-M(p-e.yyx))+1e-6);
 float ao=0.;for(int i=1;i<6;i++){float s=float(i)*.055;ao+=(s-M(p+n*s))/s*.2;}ao=clamp(1.-ao*.95,0.,1.);
 vec3 s=p*R;vec3 col;float gl=.9;
 if(kind==0){if(m.y<.5){float topy=smoothstep(.2,.75,s.y);col=vec3(.95,.11,.10);}else{col=vec3(.36,.76,.22);gl=.25;}}
 else if(kind==1){float deep=1.-ao;col=mix(vec3(1.,.965,.84),vec3(1.,.74,.26),step(.40,deep+.22*(n3(s*3.+id)-.5)));gl=.22;}
 else if(kind==2){col=vec3(1.,.70,.16);gl=1.;}

 else if(kind==4){vec2 f=s.xy;bool front=s.z>.0;col=vec3(1.,.95,.86);gl=.75;float mo=mouth(f);
  if(front){if(id<.5){float bl=length((vec2(abs(f.x),f.y)-vec2(.53,-.04))*vec2(1.,1.5));if(bl<.14)col=vec3(.95,.22,.22);}else{float tr=max(abs(abs(f.x)-.36)-.055*(1.-.5*(f.y+.5)),max(f.y-.02,-f.y-.52-.3*abs(abs(f.x)-.36)));if(tr<0.)col=vec3(.25,.52,.98);}
   {vec2 m=f-vec2(0,.52);float dm=abs(m.x)*1.9+abs(m.y)*.8-.13;if(dm<0.)col=id<.5?vec3(.95,.22,.22):vec3(.25,.52,.98);}
   if(mo<.0){col=vec3(.42,.03,.12);gl=.2;if(id<.5){if(f.y>-.155+.42*f.x*f.x)col=vec3(1.,.98,.93);if(length((f-vec2(0,-.60))*vec2(.8,1.))<.22)col=vec3(1.,.36,.38);}else if(length((f-vec2(0,-.72))*vec2(.9,1.))<.17)col=vec3(.95,.36,.48);}
   if(abs(mo)<.020||eye(f)<0.)ink=true;if(brow(f)<.0)col=id<.5?vec3(.95,.22,.22):vec3(.25,.52,.98);}}
 else if(kind==5){if(m.y<.5){col=vec3(1.,.20,.33);gl=.45;if(ao<.34)col=vec3(.70,.03,.22);if(ao<.12)ink=true;}else{col=vec3(.25,.68,.28);gl=.2;}}
 else if(kind==6){col=m.y<.5?vec3(.24,.25,.42):m.y<1.5?vec3(.55,.58,.72):vec3(.96,.80,.52);gl=m.y<1.5?.8:.1;}
 else if(kind==7){col=m.y<.5?vec3(.23,.34,.72):m.y<1.5?vec3(.98,.74,.25):m.y<2.5?vec3(1.,.98,.80):vec3(.95,.25,.25);gl=m.y>1.5&&m.y<2.5?1.:.8;if(m.y<.5&&abs(fract(s.y*7.)-.5)<.10&&s.y<.1&&s.y>-.55)col*=.55;}
 else{col=m.y<.5?vec3(.9,.09,.05):vec3(1.,.42,.25);gl=.9;}
 gl=min(gl,.8);if(kind==0&&hit&&m.y<.5&&M(p+n*.05)<.022)ink=true;if(kind==1&&ao<.40)ink=true;if(ink){col=kind==1?vec3(.36,.15,.05):kind==2?vec3(.42,.16,.02):kind==4?(id<.5?vec3(.24,.04,.08):vec3(.06,.07,.30)):kind==6||kind==7?vec3(.05,.04,.13):vec3(.20,.01,.09);n=vec3(0,0,1);gl=1.;}A=vec4(col*al,al);B=vec4(n.xy*.5+.5,ao,gl)*al;}`.replace('TAU6', '1.0471976');

// ---- the liquid: drops add up to a height, and the height gets a surface
const BLOB_V = `#version 300 es
layout(location=0) in vec4 a;layout(location=1) in vec4 b;uniform vec2 size;out vec2 q;out vec3 w;
void main(){vec2 c=vec2(gl_VertexID&1,gl_VertexID>>1)*2.-1.;q=c;w=vec3(b.x,b.y,b.w);float s=sin(b.z),k=cos(b.z);vec2 p=c*a.zw;p=vec2(p.x*k-p.y*s,p.x*s+p.y*k)+a.xy;gl_Position=vec4(p/size*vec2(2,-2)+vec2(-1,1),0,1);}`;
const BLOB_F = `#version 300 es
precision highp float;in vec2 q;in vec3 w;out vec4 o;void main(){float r=1.-dot(q,q);if(r<=0.)discard;float k=r*r*w.x;o=vec4(k,k*max(w.y,0.),k*w.z,k*step(w.y,-.5));}`;
const LIQUID = HEAD + `in vec2 uv;out vec4 o;uniform sampler2D f;uniform vec2 px,size;uniform float time,u;
float H(vec2 p){vec4 t=texture(f,p);float d=t.z/max(t.x,1e-3);return t.x-(.36+d*(2.4*fbm(p*size/u*.014)+d*2.8));}
float S(float x){return x<=0.?0.:1.5*(1.-exp(-sqrt(x)*.52));}
void main(){vec2 p=uv;float h=H(p);float sd=smoothstep(.0,.05,H(p+vec2(-7.,10.)*u/size))*.34;
 // The line is as wide as a pen, whatever the height does there: the distance follows from the slope.
 vec2 e0=px*1.5;vec2 gr=vec2(H(p+vec2(e0.x,0))-H(p-vec2(e0.x,0)),H(p+vec2(0,e0.y))-H(p-vec2(0,e0.y)))/(3.*2.);float far=h/max(length(gr),.004);
 float pen=2.6*u*mix(.75,1.5,smoothstep(-.4,.7,dot(normalize(gr+1e-5),vec2(-.5,.8))));
 float a=smoothstep(-.8,.8,far);if(h<-.25||a<=0.){o=vec4(0,0,0,sd);return;}
 vec4 raw=texture(f,p);float pulp=clamp(raw.y/max(raw.x,1e-3),0.,1.);vec2 P=p*size/u;
 vec2 e=px*3.;vec2 g=vec2(S(H(p+vec2(e.x,0)))-S(H(p-vec2(e.x,0))),S(H(p+vec2(0,e.y)))-S(H(p-vec2(0,e.y))));
 vec2 E=px*7.;g=g*1.1+.75*vec2(S(H(p+vec2(E.x,0)))-S(H(p-vec2(E.x,0))),S(H(p+vec2(0,E.y)))-S(H(p-vec2(0,E.y))));
 vec3 n=normalize(vec3(-g*2.1,1.));vec3 L=normalize(vec3(-.55,.72,.55));float d=dot(n,L);float w=.022;
 vec3 c=vec3(.93,.10,.11);
 c=mix(vec3(.60,.02,.16),c,smoothstep(.30-w,.30+w,d));c=mix(vec3(.38,.0,.17),c,smoothstep(-.02-w,-.02+w,d));
 c=mix(c,vec3(1.,.36,.22),smoothstep(.80-w,.80+w,d+.05*pulp));
 // The flesh is a lighter shape with an edge of its own.
 float fl=pulp+.5*(fbm(P*.022)-.5);c=mix(c,c*vec3(1.05,1.9,1.2)+vec3(.04,.06,.02),smoothstep(.62-.02,.62+.02,fl)*step(.30,d)*.55);
 // A light that bounces back along the shadow side, and the white shapes that make it wet.
 float b=dot(n,normalize(vec3(.62,-.60,.50)));c=mix(c,vec3(1.,.42,.50),smoothstep(.945,.96,b)*.75);
 float s=dot(n,normalize(vec3(-.50,.66,.95)));c=mix(c,vec3(1.,.97,.94),smoothstep(.962,.970,s)*step(.25,S(h)));
 bool water=raw.w>raw.x*.5;if(water){c=vec3(.33,.70,1.);c=mix(vec3(.12,.40,.93),c,smoothstep(.30-w,.30+w,d));c=mix(vec3(.08,.20,.72),c,smoothstep(-.02-w,-.02+w,d));c=mix(c,vec3(.70,.93,1.),smoothstep(.72-w,.72+w,d));c=mix(c,vec3(.45,.95,1.),smoothstep(.93,.945,b)*.8);c=mix(c,vec3(1.),smoothstep(.950,.958,s)*step(.2,S(h)));}
 c=mix(water?vec3(.04,.07,.34):vec3(.20,.01,.09),c,smoothstep(pen-.8,pen+.8,far));o=vec4(c*a,a+(1.-a)*sd);}`;

// ---- shapes in the picture, lit from where the light is now
const SHAPE_V = `#version 300 es
layout(location=0) in vec4 a;layout(location=1) in vec4 b;layout(location=2) in vec4 c;uniform vec2 size;out vec2 uv;out vec4 C;out vec3 R;flat out float fr;
void main(){vec2 k=vec2(gl_VertexID&1,gl_VertexID>>1);vec2 q=(k*2.-1.);float s=sin(b.x),n=cos(b.x);
 // turned, then stretched along the way it flies
 vec2 p=vec2(q.x*n-q.y*s,q.x*s+q.y*n)*a.z;float S=sin(c.x),K=cos(c.x);p=vec2(p.x*K+p.y*S,-p.x*S+p.y*K)*vec2(a.w,1./sqrt(a.w));p=vec2(p.x*K-p.y*S,p.x*S+p.y*K);
 gl_Position=vec4((p+a.xy)/size*vec2(2,-2)+vec2(-1,1),0,1);fr=floor(b.y+.5);uv=vec2(k.x,1.-k.y);C=vec4(b.z,b.w,c.y,c.z);R=vec3(n,s,c.w);}`;
const SHAPE_F = HEAD + `in vec2 uv;in vec4 C;in vec3 R;flat in float fr;out vec4 o;uniform sampler2D A,B;uniform float G;
void main(){vec2 cell=vec2(mod(fr,G),floor(fr/G));vec2 p=(cell+clamp(uv,.01,.99))/G;float lod=C.z;
 vec4 a=textureLod(A,p,lod),b=textureLod(B,p,lod);if(a.a<.01)discard;a.rgb/=max(a.a,.01);
 b/=max(a.a,.01);vec3 n=vec3(b.xy*2.-1.,0.);n.z=sqrt(max(1.-dot(n.xy,n.xy),0.));n.xy=vec2(n.x*R.x+n.y*R.y,-n.x*R.y+n.y*R.x);n=normalize(n);float ao=clamp(b.z,0.,1.),gl=clamp(b.w,0.,1.);
 vec3 L=normalize(vec3(-.55,.72,.55));float d=dot(n,L)*mix(1.,.55+.45*ao,.5);vec3 base=a.rgb;float w=.03;
 vec3 sh=mix(base*vec3(.66,.34,.66),base*vec3(.86,.68,.62),step(.5,base.g)*step(.5,base.r));
 vec3 c=mix(sh,base,smoothstep(.16-w,.16+w,d));c=mix(sh*vec3(.72,.60,.85),c,smoothstep(-.22-w,-.22+w,d));
 c=mix(c,min(base*vec3(1.08,1.5,1.5)+vec3(.02,.05,.03),vec3(1)),smoothstep(.80-w,.80+w,d)*step(.3,gl));
 float s=dot(n,normalize(vec3(-.50,.66,.95)));c=mix(c,vec3(1.,.98,.95),smoothstep(.962,.970,s)*step(.5,gl));
 float bk=dot(n,normalize(vec3(.66,-.55,.45)));c=mix(c,base*.55+vec3(.45,.25,.32),smoothstep(.90,.92,bk)*.6*step(.5,gl));
 if(gl>.9)c=base;
 // heat of the moment
 c=mix(c,vec3(1.,.97,.86),step(.5,C.y));o=vec4(c,1.)*a.a*C.x;}`;

// ---- light and dust
const BIT_V = `#version 300 es
layout(location=0) in vec4 a;layout(location=1) in vec4 b;layout(location=2) in vec4 c;uniform vec2 size;out vec2 q;flat out vec4 C;flat out vec4 D;
void main(){vec2 k=vec2(gl_VertexID&1,gl_VertexID>>1)*2.-1.;q=k;float s=sin(b.x),n=cos(b.x);vec2 p=k*a.zw;p=vec2(p.x*n-p.y*s,p.x*s+p.y*n)+a.xy;gl_Position=vec4(p/size*vec2(2,-2)+vec2(-1,1),0,1);C=c;D=b;}`;
const BIT_F = HEAD + `in vec2 q;flat in vec4 C;flat in vec4 D;out vec4 o;
void main(){float ty=D.y,sd=D.z,t=D.w;float r=length(q),a=0.,add=1.;vec3 c=C.rgb;
 float hand=floor(t*D.w*0.+floor(sd*97.));add=0.;
 if(ty<.5){a=pow(max(1.-r,0.),2.4);add=1.;}
 else if(ty<1.5){float x=q.x*.5+.5;float wd=sin(3.1416*pow(x,1.7));float e=wd-abs(q.y);a=smoothstep(0.,.25,e);c=mix(c,vec3(1.,1.,.94),smoothstep(.30,.45,e));}
 else if(ty<2.5){ // a puff: round heaps, one light, eaten from behind
  float d=9.,d2=9.;for(int i=0;i<7;i++){float f=float(i)+floor(sd*50.)*7.;float an=f*.9+h1(f);vec2 k=vec2(cos(an),sin(an))*.50*(i==0?0.:1.);float z=(i==0?.52:.26+.16*h1(f+3.))*(1.-1.*pow(t,3.)*(.8+.4*h1(f+7.)));d=min(d,length(q-k)-z);d2=min(d2,length(q-k-vec2(-.10,.12))-z*.90);}
  vec2 m=q-vec2(.30,-.34)*(1.-t*.5);float eat=length(m)-mix(-.1,.62,t*t)+.20*(fbm(q*3.+sd*9.)-.5);d=max(d,-eat);
  float aa=fwidth(d)*1.1;a=smoothstep(aa,-aa,d);vec3 dk=c*vec3(.74,.60,.78);c=mix(dk,c,smoothstep(aa,-aa,d2));c=mix(c,c*vec3(.34,.20,.30),smoothstep(-.075-aa,-.075+aa,d));}
 else if(ty<3.5){ // a shock: a brush drawn round, broken where it runs dry
  float wd=mix(.085,.0,t)*(1.9*n2(normalize(q+1e-5)*1.5+sd*20.)-.45);float e=abs(r-.88)-max(wd,-.02);a=smoothstep(.012,-.012,e);}
 else if(ty<4.5){ // the star of a hit: a flat shape, white inside its colour
  float an=atan(q.y,q.x)/6.28318;float k=0.,k2=0.;float n=13.;float z=an*n+sd*n;float id=mod(floor(z),n);float len=.42+.58*h1(id+sd*31.);float x=abs(fract(z)-.5)*2.;
  float edge=mix(len,.20,pow(x,.55));k=smoothstep(.012,-.012,r-edge);k2=smoothstep(.012,-.012,r-edge*.66);a=k*smoothstep(-.01,.01,r-max(t*1.3-.45,0.));c=mix(c,vec3(1.,1.,.95),k2);}
 else if(ty<5.5){float aa=fwidth(r);a=smoothstep(1.,1.-aa*1.5,r);float lt=length(q-vec2(-.16,.18));c=mix(c*vec3(.62,.25,1.3),c,smoothstep(.80+aa,.80-aa,lt));c=mix(c,vec3(1.),smoothstep(.22+aa,.22-aa,length(q-vec2(-.34,.36))));c=mix(c,vec3(.20,.01,.09),smoothstep(.72,.72+aa*1.5,r));}
 else if(ty<6.5){ // a glint
  float z=sin(3.1416*min(t*1.15,1.));vec2 k=abs(q)/max(z,.01);float e=pow(k.x,.5)+pow(k.y,.5);a=smoothstep(1.,.93,e);c=mix(c,vec3(1.),smoothstep(.86,.78,e));}
 else if(ty<7.5){ // focus lines: they all point at the hit
  float an=atan(q.y*D.x*0.+q.y,q.x)/6.28318;float n=96.;float z=(an+sd)*n;float id=mod(floor(z),n);float x=abs(fract(z)-.5)*2.;float from=.20+.34*h1(id+sd*77.);float on=step(.46,h1(id+sd*13.));
  a=on*smoothstep(0.,.03,(r-from)*.55*h1(id+4.)-x*.5*.5*min(r,1.)+.0);}
 else if(ty<8.5){ // fire: heaps in flat tones that cool from the outside in, and end as smoke
  float d=9.,l=9.;for(int i=0;i<8;i++){float f=float(i)+floor(sd*60.)*8.;float an=f*.8+h1(f);vec2 k=vec2(cos(an),sin(an))*.47*(i==0?0.:1.);float z=(i==0?.55:.27+.17*h1(f+3.))*(1.-1.05*pow(t,4.)*(.8+.4*h1(f+7.)));d=min(d,length(q-k)-z);l=min(l,length(q-k-vec2(-.05,.07))-z);}
  float w=.10*(fbm(q*4.+sd*31.)-.5);d+=w;l+=w*1.6;vec2 m=q-vec2(.25,-.30);d=max(d,mix(-.2,.75,pow(t,2.6))-length(m)-.25*(fbm(q*3.+sd*9.)-.5));
  float aa=fwidth(d)*1.1;a=smoothstep(aa,-aa,d);float v=-l*1.5+1.05-t*1.95;
  vec3 k=vec3(.20,.13,.24);k=mix(k,vec3(.33,.22,.34),smoothstep(0.,.02,-l-.16));k=mix(k,vec3(.72,.08,.10),smoothstep(0.,.02,v-.10));k=mix(k,vec3(1.,.36,.08),smoothstep(0.,.02,v-.34));k=mix(k,vec3(1.,.74,.16),smoothstep(0.,.02,v-.62));k=mix(k,vec3(1.,.97,.78),smoothstep(0.,.02,v-.92));
  c=mix(k,vec3(.16,.03,.10),smoothstep(-.045-aa,-.045+aa,d));}
 else if(ty<9.5){ // the dark behind a screen that is gone; it burns open again
  float n=fbm(q*5.+sd*7.);float e=mix(-.35,1.75,pow(t,1.25))+.5*(n-.5)-r;float f=fwidth(e);a=smoothstep(f,-f,e);c=mix(vec3(.05,.03,.08),vec3(.10,.06,.14),step(.52,fbm(q*3.+sd)));c=mix(c,vec3(1.,.48,.10),smoothstep(-.045,-.035,e)*step(.02,t));c=mix(c,vec3(1.,.92,.55),smoothstep(-.020,-.012,e)*step(.02,t));}
 else if(ty<10.5){ // a cut-in: a strip with two eyes that can't believe it
  float asp=C.r;float op=min(smoothstep(0.,.07,t),smoothstep(1.,.90,t));float beat=floor(t*26.);float jag=.05*(n2(vec2(q.x*16.,beat*3.1))-.5);float e=op*.90+jag-abs(q.y);if(e<=0.){o=vec4(0);return;}a=1.;
  vec2 p=vec2(q.x*asp,-q.y)*.92;c=vec3(.80,.84,1.);c=mix(c,vec3(.60,.62,.93),smoothstep(-.01,.01,p.y-.30+.10*sin(p.x*2.2)));
  // gloom in lines from above
  float ln=p.x*15.;float li=floor(ln);float L=.95*h1(li+5.);c=mix(c,vec3(.24,.20,.55),step(abs(fract(ln)-.5),.10*smoothstep(.95-L,1.,p.y)+.03)*step(.95-L,p.y));
  vec2 sh=vec2(h1(beat)-.5,h1(beat+9.)-.5)*.022;
  float gap=.98;for(int k=0;k<2;k++){float sg=k==0?-1.:1.;vec2 m=p-vec2(sg*gap,-.10);m.x*=sg;
   float wide=mix(.55,1.,smoothstep(.05,.16,t));vec2 z=vec2(m.x/.62,(m.y)/(.56*wide*(m.y>0.?1.:.86)));float ee=length(vec2(pow(abs(z.x),1.25)*sign(z.x),z.y))-1.;
   float sk=abs(m.x);c=mix(c,vec3(.50,.50,.86),smoothstep(.015,0.,ee-.13)*step(m.y,0.)*.9);
   c=mix(c,vec3(1.),smoothstep(.012,-.012,ee));c=mix(c,vec3(.74,.80,.98),smoothstep(.012,-.012,ee)*smoothstep(-.01,.01,m.y-.26*wide-.06*m.x));
   vec2 i=m-sh*3.-vec2(-.04,.0);float ir=length(i*vec2(1.,.92));
   if(ee<0.){c=mix(c,vec3(.10,.05,.25),smoothstep(.212,.204,ir));c=mix(c,vec3(.95,.30,.32),smoothstep(.178,.170,ir));c=mix(c,vec3(1.,.66,.36),smoothstep(.178,.170,ir)*step(i.y,-.03));c=mix(c,vec3(.10,.03,.18),smoothstep(.082,.074,ir));c=mix(c,vec3(1.),smoothstep(.058,.050,length(i-vec2(-.085*sg,.085))));
    float vn=abs(m.y*.6+.05*sin(m.x*22.)-.10*sign(m.y))-.007;c=mix(c,vec3(.95,.42,.50),step(vn,0.)*step(.36,abs(m.x))*.8);}
   float lash=.10*(.55+.45*smoothstep(-.6,.5,m.x))*smoothstep(-.02,.30,m.y)+.022;c=mix(c,vec3(.08,.03,.18),smoothstep(.01,-.01,abs(ee+.0)-lash*1.5));
   for(int j=0;j<3;j++){vec2 b=m-vec2(.46+.10*float(j),.40-.13*float(j));vec2 dr=normalize(vec2(.8,.62-.12*float(j)));float al=dot(b,dr),ac=abs(dot(b,vec2(-dr.y,dr.x)));c=mix(c,vec3(.08,.03,.18),step(0.,al)*step(al,.24)*step(ac,.055*(1.-al/.24)));}
   vec2 bw=m-vec2(-.02,.74);float bd=abs(bw.y+.42*bw.x*bw.x-.03)-.050*(1.-.9*abs(bw.x)/.55);c=mix(c,vec3(.08,.03,.18),step(bd,0.)*step(abs(bw.x),.52));}
  // a drop of sweat
  vec2 w=(p-vec2(1.95,.05-.25*t))*vec2(1.,.8);float dr=length(w-vec2(0,-.05))-.10;dr=min(dr,max(abs(w.x)-.10*(1.-(w.y+.02)/.24),max(-w.y-.02,w.y-.22)));c=mix(c,vec3(.10,.12,.42),step(dr,.022));c=mix(c,vec3(.45,.85,1.),step(dr,0.));c=mix(c,vec3(1.),step(length(w-vec2(-.03,-.03)),.028));
  // speed in from both ends, then the edges
  float se=abs(q.x);float y2=q.y*26.;float id=floor(y2);float from=1.-.42*h1(id+beat*7.);c=mix(c,vec3(.08,.03,.18),step(from,se)*step(abs(fract(y2)-.5),.5*(se-from)/(1.001-from)));
  c=mix(c,vec3(1.,.97,.92),step(e,.100));c=mix(c,vec3(.08,.03,.18),step(e,.052));}
 else if(ty<11.5){ // the beam of a torch, in two flat tones
  float x=q.x*.5+.5;float wd=mix(.05,.97,x);float e=(wd-abs(q.y));float f=fwidth(e);vec2 z=vec2((q.x-1.)*C.r,q.y*C.g);z=vec2(z.x*cos(D.x)-z.y*sin(D.x),z.x*sin(D.x)+z.y*cos(D.x))/C.b*vec2(1.,1.486);c=vec3(1.,.95,.68);a=smoothstep(.995,1.005,length(z))*smoothstep(-f,f,e)*(.34+.30*smoothstep(-f,f,wd*.62-abs(q.y)))*(1.-.45*x);}
 else if(ty<12.5){float f=fwidth(r);a=smoothstep(1.,1.-2.*f,r)*(.30+.24*smoothstep(.80+f,.80-f,r));}
 else if(ty<13.5){ // the mark of someone who has had enough
  float pu=1.+.08*sin(t*50.);vec2 m=abs(q)*1.02/pu;float e=abs(length(m-vec2(.98,.98))-.68)-.165*smoothstep(1.15,.5,max(m.x,m.y));e=max(e,max(m.x,m.y)-.90);float f=fwidth(e);a=smoothstep(.075+f,.075-f,e);c=mix(vec3(.20,.01,.09),c,smoothstep(f,-f,e));}
 else{ // a petal that turns over in the air
  float k=cos(t*D.w*0.+t*(7.+9.*h1(sd*50.))+sd*40.);vec2 m=vec2(q.x/max(abs(k),.16),q.y);float wd=.80*sqrt(max(0.,1.-m.y*m.y))*(1.-.30*m.y);float notch=smoothstep(.16,.0,abs(m.x))*.24;float e=min(wd-abs(m.x),(.98-notch-m.y)*.9);float f=fwidth(e);a=smoothstep(-f,f,e);c=k>0.?c:c*vec3(.80,.55,.72);c=mix(c,c*vec3(.86,.62,.74),step(.0,m.x*sign(k)+.25*m.y-.05));c=mix(c,min(c+.25,1.),step(abs(m.x+.20),.05)*step(abs(m.y-.15),.42));c=mix(vec3(.34,.03,.16),c,smoothstep(.13-f,.13+f,e));}
 a*=C.a;o=vec4(c*a,a*(1.-add));}`;
const CARD_F = `#version 300 es
precision highp float;in vec2 uv;in vec4 C;in vec3 R;flat in float fr;out vec4 o;uniform sampler2D A;uniform vec3 pal[8];
void main(){vec2 p=(vec2(mod(fr,4.),floor(fr/4.))+vec2(uv.x,1.-uv.y))/4.;vec4 a=texture(A,p);if(a.a<.01)discard;vec3 k=a.rgb/a.a;int i=int(C.y+.5)*2;vec3 c=pal[i]*k.r+pal[i+1]*k.g+vec3(1)*k.b+vec3(.10,.01,.08)*max(0.,1.-k.r-k.g-k.b);o=vec4(c,1.)*a.a*C.x;}`;
// The film itself, in pieces: where a corner is, where it was in the picture, how far the edge is, and its light.
const GLASS_V = `#version 300 es
layout(location=0) in vec4 a;layout(location=1) in vec4 b;uniform vec2 size;out vec2 uv;out vec4 C;out vec2 P;void main(){gl_Position=vec4(a.xy/size*vec2(2,-2)+vec2(-1,1),0,1);uv=a.zw;C=b;P=a.xy;}`;
const GLASS_F = `#version 300 es
precision highp float;in vec2 uv;in vec4 C;in vec2 P;out vec4 o;uniform sampler2D f;uniform float u;uniform vec4 box;
void main(){float e=C.x/u;float line=smoothstep(3.2,1.8,e);if(C.w<.5){float k=smoothstep(2.4,1.2,e);float d=smoothstep(4.6,3.4,e)*.5;o=vec4(vec3(.96,1.,1.)*k,max(k,d));return;}
 vec2 q=(uv-box.xy)/box.zw;vec3 c=q.x<0.||q.y<0.||q.x>1.||q.y>1.?vec3(.01):texture(f,q).rgb;if(C.z<0.)c=vec3(.20,.24,.42);
 float l=C.y;c=l>.62?c*1.12+vec3(.20,.22,.25):l>.25?c:c*vec3(.52,.48,.68);
 float s=fract((uv.x+uv.y*.55)/(210.*u)+l*3.);c+=vec3(.30,.34,.38)*(step(.10,s)*step(s,.20)+step(.24,s)*step(s,.27))*step(.35,l);
 c=mix(c,vec3(.93,1.,1.),smoothstep(7.5,6.2,e)*step(.4,l));c=mix(c,vec3(.05,.03,.12),line);o=vec4(min(c,1.),1.);}`;
const SOFT = `#version 300 es
precision highp float;in vec2 uv;out vec4 o;uniform sampler2D f;uniform vec2 d;void main(){vec4 s=texture(f,uv)*.227;s+=(texture(f,uv+d*1.385)+texture(f,uv-d*1.385))*.316;s+=(texture(f,uv+d*3.231)+texture(f,uv-d*3.231))*.0703;o=s;}`;
const BRIGHT = `#version 300 es
precision highp float;in vec2 uv;out vec4 o;uniform sampler2D f;void main(){vec4 s=texture(f,uv);float l=max(s.r,max(s.g,s.b));o=vec4(s.rgb*smoothstep(.95,2.1,l+min(s.r,s.g)*.5),0);}`;
const COPY = `#version 300 es
precision highp float;in vec2 uv;out vec4 o;uniform sampler2D f,g;uniform float k;void main(){vec4 c=texture(f,uv);vec3 b=texture(g,uv).rgb*k;c.rgb+=b;c.rgb=min(c.rgb,vec3(1));c.a=clamp(max(c.a,max(b.r,max(b.g,b.b))*.35),0.,1.);o=min(c,vec4(1));}`;

// ---- letters, drawn with a broad brush once: red is the light tone, green the dark one, blue white, nothing is ink
const LETTERS = ['H', 'A', 'S', '!', '?', 'B', 'R', 'V', 'O', 'M', 'K'];
const INKS = [1, 0.86, 0.2, 1, 0.5, 0.1, /* water, hush */ 1, 1, 1, 0.66, 0.78, 1, /* red */ 1, 0.28, 0.24, 0.74, 0.04, 0.2, /* roses */ 1, 0.95, 0.9, 1, 0.5, 0.64];
function alphabet() {
  // Strokes as lines through points, each with how broad the brush is there.
  type P = [number, number, number];
  const ring = (x: number, y: number, rx: number, ry: number, a0: number, a1: number, w: (q: number) => number): P[] => Array.from({ length: 41 }, (_, i) => { const q = i / 40, a = a0 + (a1 - a0) * q; return [x + Math.cos(a) * rx, y + Math.sin(a) * ry, w(q)]; });
  const fat = (a: number, b: number) => (q: number) => a + (b - a) * Math.sin(q * Math.PI);
  const shapes: Record<string, P[][]> = {
    H: [[[27, 13, 20], [24, 88, 13]], [[73, 11, 15], [77, 90, 22]], [[22, 56, 12], [80, 45, 17]]],
    A: [[[53, 9, 15], [18, 90, 21]], [[50, 10, 19], [84, 89, 15]], [[28, 66, 12], [76, 60, 15]]],
    S: [[[80, 24, 14], ...ring(52, 30, 26, 19, -0.5, -Math.PI - 0.6, fat(16, 21)), [50, 50, 23], ...ring(50, 69, 28, 20, -0.9, Math.PI - 0.1, fat(21, 17)), [16, 78, 11]]],
    '!': [[[54, 6, 27], [48, 62, 10]], [[46, 82, 19], [47, 84, 19]]],
    '?': [[...ring(50, 31, 24, 21, -Math.PI + 0.1, 1.0, fat(13, 22)), [48, 56, 17], [46, 66, 13]], [[45, 84, 18], [46, 86, 18]]],
    B: [[[28, 10, 19], [25, 91, 17]], [[24, 16, 15], ...ring(50, 30, 23, 16, -1.5, 1.6, fat(14, 19)), [28, 48, 14]], [[28, 49, 13], ...ring(53, 67, 27, 19, -1.5, 1.6, fat(14, 22)), [24, 86, 15]]],
    R: [[[28, 11, 18], [25, 91, 19]], [[22, 17, 15], ...ring(52, 32, 25, 18, -1.5, 1.7, fat(14, 21)), [30, 52, 13]], [[46, 52, 15], [84, 90, 20]]],
    V: [[[18, 11, 20], [51, 88, 15]], [[83, 10, 15], [49, 89, 19]]],
    O: [ring(50, 50, 30, 33, -2.2, 4.2, fat(15, 22))],
    M: [[[24, 12, 18], [17, 90, 16]], [[24, 13, 15], [50, 64, 15]], [[78, 11, 14], [49, 65, 16]], [[77, 12, 16], [85, 90, 21]]],
    K: [[[28, 10, 20], [25, 91, 16]], [[80, 11, 13], [30, 58, 18]], [[44, 46, 15], [84, 90, 21]]],
  };
  const Z = 256, c = document.createElement('canvas'); c.width = c.height = Z * 4; const q = c.getContext('2d')!;
  LETTERS.forEach((l, i) => {
    const path = new Path2D();
    for (const s of shapes[l]) {
      const side = (d: number) => s.map(([x, y, w], j) => { const a = s[Math.max(0, j - 1)], b = s[Math.min(s.length - 1, j + 1)], n = Math.hypot(b[0] - a[0], b[1] - a[1]) || 1; return [x - ((b[1] - a[1]) / n) * w * 0.5 * d, y + ((b[0] - a[0]) / n) * w * 0.5 * d]; });
      const one = new Path2D(); [...side(1), ...side(-1).reverse()].forEach(([x, y], j) => (j ? one.lineTo(x, y) : one.moveTo(x, y))); one.closePath(); path.addPath(one);
    }
    q.save(); q.translate((i % 4) * Z, Math.floor(i / 4) * Z); q.beginPath(); q.rect(0, 0, Z, Z); q.clip(); q.translate(Z * 0.11, Z * 0.11); q.scale((Z * 0.78) / 100, (Z * 0.78) / 100); q.lineJoin = 'miter'; q.miterLimit = 2.4;
    q.strokeStyle = '#000'; q.fillStyle = '#000'; q.lineWidth = 19; q.stroke(path); q.save(); q.translate(3, 5); q.stroke(path); q.restore();
    q.strokeStyle = '#00f'; q.lineWidth = 8.5; q.stroke(path); q.strokeStyle = '#000'; q.lineWidth = 3.4; q.stroke(path);
    q.fillStyle = '#f00'; q.fill(path, 'nonzero'); q.save(); q.clip(path, 'nonzero'); q.fillStyle = '#0f0'; q.beginPath(); q.moveTo(0, 62); for (let x = 0; x <= 100; x += 10) q.lineTo(x, 60 - x * 0.12 + (x % 20 ? 5 : -4)); q.lineTo(100, 100); q.lineTo(0, 100); q.fill();
    q.strokeStyle = '#00f'; q.lineWidth = 3; q.beginPath(); q.moveTo(0, 27); q.lineTo(100, 15); q.stroke(); q.restore(); q.restore();
  });
  return c;
}

type G = WebGL2RenderingContext;
interface Target { t: WebGLTexture; f: WebGLFramebuffer; w: number; h: number }
export type Bit = { x: number; y: number; vx: number; vy: number; w: number; h: number; grow: number; drag: number; fall: number; turn: number; spin: number; type: number; seed: number; age: number; life: number; c: [number, number, number]; a: number; along?: boolean; in?: number; front?: boolean };
export type Shape = { x: number; y: number; size: number; stretch: number; roll: number; way: number; frame: number; a: number; heat: number; blur: number };
export type Drop = { x: number; y: number; rx: number; ry: number; w: number; pulp: number; turn: number; gone: number };
/** A letter drawn by hand: which one, and whose colours. */
export type Card = { x: number; y: number; size: number; l: string; pal?: number; turn?: number; a?: number; wide?: number };
export interface Piece { at: [number, number]; mid: [number, number]; go: [number, number, number]; axis: [number, number]; spin: number; edge: [number, number][]; far: number }
export interface Film { el: HTMLVideoElement | HTMLImageElement; x: number; y: number; w: number; h: number }
export interface Act { life: number; step(dt: number, t: number, s: Stage): void; draw(t: number, s: Stage): void }

export class Stage {
  w = 0; h = 0; u = 1;
  bits: Bit[] = []; shapes: Shape[] = []; over: Shape[] = []; drops: Drop[] = [];
  acts: { a: Act; t: number }[] = [];
  /** How hard the picture is hit: the player shakes the film by it. */
  kick = 0;
  cards: Card[] = []; pieces: { list: Piece[]; a: number; reach: number }[] = [];
  /** Where the film is right now, for when it goes to pieces. */
  film: (() => Film | null) | null = null;
  private g: G; private p: Record<string, { p: WebGLProgram; u: Record<string, WebGLUniformLocation | null> }> = {};
  private vao: WebGLVertexArrayObject; private buf: WebGLBuffer; private sheets: [WebGLTexture, WebGLTexture][] = []; private letters!: WebGLTexture; private shot: WebGLTexture | null = null; private box = [0, 0, 1, 1];
  private field!: Target; private scene!: Target; private glow!: [Target, Target]; private made = ''; private time = 0;
  constructor(private c: HTMLCanvasElement) {
    const g = c.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: false, powerPreference: 'high-performance' });
    if (!g || !g.getExtension('EXT_color_buffer_float') && !g.getExtension('EXT_color_buffer_half_float')) throw new Error('no webgl2');
    this.g = g;
    this.vao = g.createVertexArray()!; this.buf = g.createBuffer()!;
    for (const [n, v, f] of [['sculpt', FULL, SCULPT], ['blob', BLOB_V, BLOB_F], ['liquid', FULL, LIQUID], ['shape', SHAPE_V, SHAPE_F], ['bit', BIT_V, BIT_F], ['soft', FULL, SOFT], ['bright', FULL, BRIGHT], ['copy', FULL, COPY], ['card', SHAPE_V, CARD_F], ['glass', GLASS_V, GLASS_F]] as const) this.p[n] = this.link(v, f);
    this.sculpt(0); this.sculpt(1); this.letters = this.picture(alphabet(), true);
  }
  private link(v: string, f: string) {
    const g = this.g, p = g.createProgram()!;
    for (const [k, s] of [[g.VERTEX_SHADER, v], [g.FRAGMENT_SHADER, f]] as const) { const o = g.createShader(k)!; g.shaderSource(o, s); g.compileShader(o); if (!g.getShaderParameter(o, g.COMPILE_STATUS)) throw new Error(g.getShaderInfoLog(o) + ''); g.attachShader(p, o); }
    g.linkProgram(p); if (!g.getProgramParameter(p, g.LINK_STATUS)) throw new Error(g.getProgramInfoLog(p) + '');
    return { p, u: new Proxy({} as Record<string, WebGLUniformLocation | null>, { get: (o, k: string) => (o[k] ??= g.getUniformLocation(p, k)) }) };
  }
  private target(w: number, h: number, half: boolean): Target {
    const g = this.g, t = g.createTexture()!, f = g.createFramebuffer()!;
    g.bindTexture(g.TEXTURE_2D, t); g.texStorage2D(g.TEXTURE_2D, 1, half ? g.RGBA16F : g.RGBA8, w, h);
    for (const [a, b] of [[g.TEXTURE_MIN_FILTER, g.LINEAR], [g.TEXTURE_MAG_FILTER, g.LINEAR], [g.TEXTURE_WRAP_S, g.CLAMP_TO_EDGE], [g.TEXTURE_WRAP_T, g.CLAMP_TO_EDGE]]) g.texParameteri(g.TEXTURE_2D, a, b);
    g.bindFramebuffer(g.FRAMEBUFFER, f); g.framebufferTexture2D(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, g.TEXTURE_2D, t, 0);
    return { t, f, w, h };
  }
  private picture(src: TexImageSource, mips: boolean) {
    const g = this.g, t = g.createTexture()!; g.bindTexture(g.TEXTURE_2D, t); g.pixelStorei(g.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true); g.texImage2D(g.TEXTURE_2D, 0, g.RGBA, g.RGBA, g.UNSIGNED_BYTE, src); g.pixelStorei(g.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    if (mips) g.generateMipmap(g.TEXTURE_2D);
    g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MIN_FILTER, mips ? g.LINEAR_MIPMAP_LINEAR : g.LINEAR); g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MAG_FILTER, g.LINEAR); for (const k of [g.TEXTURE_WRAP_S, g.TEXTURE_WRAP_T]) g.texParameteri(g.TEXTURE_2D, k, g.CLAMP_TO_EDGE);
    return t;
  }
  /** The film as it is this instant. Where the browser won't hand it over, the pieces are dark glass. */
  grab() {
    const c = document.createElement('canvas'), q = c.getContext('2d')!; let f: Film | null = null;
    try { f = this.film?.() ?? null; } catch { /* no film, no picture */ }
    c.width = 960; c.height = f ? Math.max(2, Math.round((960 * f.h) / f.w)) : 540; q.fillStyle = '#1a1830'; q.fillRect(0, 0, c.width, c.height);
    try { if (f) q.drawImage(f.el, 0, 0, c.width, c.height); } catch { /* stays dark */ }
    if (this.shot) this.g.deleteTexture(this.shot);
    try { this.shot = this.picture(c, false); } catch { const e = document.createElement('canvas'), d = e.getContext('2d')!; d.fillStyle = '#1a1830'; d.fillRect(0, 0, e.width, e.height); this.shot = this.picture(e, false); }
    this.box = f ? [f.x, f.y, f.w, f.h] : [0, 0, this.w, this.h];
  }
  /** Gives the graphics card back what it was lent. */
  end() { this.acts = []; this.bits = []; this.g.getExtension('WEBGL_lose_context')?.loseContext(); }
  private sculpt(second: number) {
    const g = this.g, S = 1536, f = g.createFramebuffer();
    const made = [0, 1].map(() => { const t = g.createTexture()!; g.bindTexture(g.TEXTURE_2D, t); g.texStorage2D(g.TEXTURE_2D, 5, g.RGBA8, S, S); g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MIN_FILTER, g.LINEAR_MIPMAP_LINEAR); g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MAG_FILTER, g.LINEAR); return t; });
    g.bindFramebuffer(g.FRAMEBUFFER, f); made.forEach((t, i) => g.framebufferTexture2D(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0 + i, g.TEXTURE_2D, t, 0)); g.drawBuffers([g.COLOR_ATTACHMENT0, g.COLOR_ATTACHMENT1]);
    g.viewport(0, 0, S, S); g.disable(g.BLEND); g.useProgram(this.p.sculpt.p); g.uniform1i(this.p.sculpt.u.second, second); g.bindVertexArray(this.vao); g.drawArrays(g.TRIANGLES, 0, 3);
    for (const t of made) { g.bindTexture(g.TEXTURE_2D, t); g.generateMipmap(g.TEXTURE_2D); }
    g.deleteFramebuffer(f); this.sheets.push([made[0], made[1]]);
  }
  /** Many of one thing at once: `data` holds `n` floats for each. */
  private many(data: number[], n: number, count: number) {
    const g = this.g; g.bindVertexArray(this.vao); g.bindBuffer(g.ARRAY_BUFFER, this.buf); g.bufferData(g.ARRAY_BUFFER, new Float32Array(data), g.STREAM_DRAW);
    for (let i = 0; i < 3; i++) if (i * 4 < n) { g.enableVertexAttribArray(i); g.vertexAttribPointer(i, 4, g.FLOAT, false, n * 4, i * 16); g.vertexAttribDivisor(i, 1); } else g.disableVertexAttribArray(i);
    g.drawArraysInstanced(g.TRIANGLE_STRIP, 0, 4, count);
  }
  private bare() { for (let i = 0; i < 3; i++) this.g.disableVertexAttribArray(i); }

  private glass(use: (n: string) => Record<string, WebGLUniformLocation | null>, tex: (i: number, t: WebGLTexture) => void) {
    const g = this.g; if (!this.pieces.length) return;
    for (const { list, a, reach } of this.pieces) {
      const v: number[] = [], F = 900 * this.u, flying = a > 0;
      const order = flying ? [...list].sort((p, q) => p.go[2] - q.go[2]) : list;
      for (const p of order) {
        if (!flying && p.far > reach) continue;
        const k = p.spin * a, c = Math.cos(k), s = Math.sin(k), [ax, ay] = p.axis, slow = (1 - Math.exp(-1.1 * a)) / 1.1, z0 = p.go[2] * slow;
        const put = (x: number, y: number) => { // turned about an axis in the picture, moved, seen in perspective
          const d = ax * x + ay * y, X = x * c + ax * d * (1 - c), Y = y * c + ay * d * (1 - c), Z = (ax * y - ay * x) * s + z0, m = F / Math.max(F * 0.12, F - Z);
          return [this.w / 2 + (p.mid[0] + p.go[0] * slow + X - this.w / 2) * m, this.h / 2 + (p.mid[1] + p.go[1] * slow + 620 * this.u * a * a + Y - this.h / 2) * m];
        };
        if (flying && z0 > F * 0.66) continue;
        const nz = c, lit = 0.5 + 0.5 * Math.sin(k * 1.7 + p.axis[0] * 3), m0 = put(0, 0), n = p.edge.length, film = flying ? 1 : 0, lx = flying ? lit : 0.5;
        let inner = 1e9; for (let i = 0; i < n; i++) { const [x0, y0] = p.edge[i], [x1, y1] = p.edge[(i + 1) % n]; inner = Math.min(inner, Math.abs(x0 * y1 - x1 * y0) / Math.hypot(x1 - x0, y1 - y0)); }
        const at = (x: number, y: number, e: number, q = put(x, y)) => v.push(q[0], q[1], p.mid[0] + x, p.mid[1] + y, e, lx, nz, film);
        for (let i = 0; i < n; i++) { const e0 = p.edge[i], e1 = p.edge[(i + 1) % n], d = Math.abs(e0[0] * e1[1] - e1[0] * e0[1]) / Math.hypot(e1[0] - e0[0], e1[1] - e0[1]); at(0, 0, d, m0); at(e0[0], e0[1], 0); at(e1[0], e1[1], 0); }
      }
      if (!v.length) continue;
      const u = use('glass'); g.bindVertexArray(this.vao); g.bindBuffer(g.ARRAY_BUFFER, this.buf); g.bufferData(g.ARRAY_BUFFER, new Float32Array(v), g.STREAM_DRAW);
      for (let i = 0; i < 2; i++) { g.enableVertexAttribArray(i); g.vertexAttribPointer(i, 4, g.FLOAT, false, 32, i * 16); g.vertexAttribDivisor(i, 0); } g.disableVertexAttribArray(2);
      tex(0, this.shot ?? this.letters); g.uniform1i(u.f, 0); g.uniform2f(u.size, this.w, this.h); g.uniform1f(u.u, this.u); g.uniform4f(u.box, this.box[0], this.box[1], this.box[2], this.box[3]);
      g.drawArrays(g.TRIANGLES, 0, v.length / 8);
    }
  }

  private flash = -9;
  bit(b: Partial<Bit> & { x: number; y: number; type: number; life: number; w: number }) {
    // One burst of focus lines a second at most: many throws at once must not flicker.
    if (b.type === 7) { const since = this.time - this.flash; if (since > 1.1) this.flash = this.time; else if (since > 0.02) return; }
    this.bits.push({ vx: 0, vy: 0, h: b.w, grow: 0, drag: 0, fall: 0, turn: 0, spin: 0, seed: Math.random(), age: -(b.in ?? 0), c: [1, 1, 1], a: 1, ...b } as Bit);
  }
  play(a: Act) { this.acts.push({ a, t: 0 }); }
  get busy() { return this.acts.length > 0 || this.bits.length > 0; }

  step(dt: number) {
    this.time += dt; this.kick *= Math.exp(-9 * dt);
    for (const q of this.acts) { q.t += dt; q.a.step(dt, q.t, this); }
    this.acts = this.acts.filter((q) => q.t < q.a.life);
    for (const b of this.bits) {
      b.age += dt; if (b.age < 0) continue;
      const k = Math.exp(-b.drag * dt); b.vx *= k; b.vy = b.vy * k + b.fall * dt; b.x += b.vx * dt; b.y += b.vy * dt; b.turn = b.along ? Math.atan2(b.vy, b.vx) : b.turn + b.spin * dt;
    }
    this.bits = this.bits.filter((b) => b.age < b.life);
  }

  measure() { this.w = this.c.clientWidth || 1; this.h = this.c.clientHeight || 1; this.u = Math.min(this.h / 720, this.w / 1000); }
  paint(scale = 1) {
    const g = this.g, { c } = this; this.measure();
    const W = Math.max(2, Math.round(this.w * scale)), H = Math.max(2, Math.round(this.h * scale));
    if (this.made !== `${W} ${H}`) {
      this.made = `${W} ${H}`; c.width = W; c.height = H;
      for (const t of [this.field, this.scene, ...(this.glow ?? [])]) if (t) { g.deleteTexture(t.t); g.deleteFramebuffer(t.f); }
      this.field = this.target(Math.ceil(W / 2), Math.ceil(H / 2), true); this.scene = this.target(W, H, true); this.glow = [this.target(Math.ceil(W / 4), Math.ceil(H / 4), true), this.target(Math.ceil(W / 4), Math.ceil(H / 4), true)];
    }
    this.shapes = []; this.over = []; this.drops = []; this.cards = []; this.pieces = [];
    for (const q of this.acts) q.a.draw(q.t, this);
    const use = (n: string) => { const p = this.p[n]; g.useProgram(p.p); return p.u; };
    const to = (t: Target | null) => { g.bindFramebuffer(g.FRAMEBUFFER, t ? t.f : null); g.viewport(0, 0, t ? t.w : W, t ? t.h : H); };
    const tex = (i: number, t: WebGLTexture) => { g.activeTexture(g.TEXTURE0 + i); g.bindTexture(g.TEXTURE_2D, t); };
    g.enable(g.BLEND); g.clearColor(0, 0, 0, 0);
    if (this.drops.length) {
      to(this.field); g.clear(g.COLOR_BUFFER_BIT); g.blendFunc(g.ONE, g.ONE); const u = use('blob'); g.uniform2f(u.size, this.w, this.h);
      this.many(this.drops.flatMap((d) => [d.x, d.y, d.rx, d.ry, d.w, d.pulp, d.turn, d.gone]), 8, this.drops.length);
    }
    to(this.scene); g.clear(g.COLOR_BUFFER_BIT); g.blendFunc(g.ONE, g.ONE_MINUS_SRC_ALPHA);
    if (this.drops.length) { this.bare(); const u = use('liquid'); tex(0, this.field.t); g.uniform1i(u.f, 0); g.uniform2f(u.px, 1 / this.field.w, 1 / this.field.h); g.uniform2f(u.size, this.w, this.h); g.uniform1f(u.time, this.time); g.uniform1f(u.u, this.u); g.drawArrays(g.TRIANGLES, 0, 3); }
    const shapes = (all: Shape[]) => [0, 1].forEach((k) => { const list = all.filter((s) => (s.frame >= 100 ? 1 : 0) === k); if (!list.length) return; const u = use('shape'); tex(0, this.sheets[k][0]); tex(1, this.sheets[k][1]); g.uniform1f(u.G, k ? 4 : 8); g.uniform1i(u.A, 0); g.uniform1i(u.B, 1); g.uniform2f(u.size, this.w, this.h); this.many(list.flatMap((s) => [s.x, s.y, s.size, s.stretch, s.roll, s.frame % 100, s.a, s.heat, s.way, s.blur, 0, 0]), 12, list.length); });
    const bits = (list: Bit[]) => { if (!list.length) return; const u = use('bit'); g.uniform2f(u.size, this.w, this.h); this.many(list.flatMap((b) => { const k = b.age / b.life, z = 1 + b.grow * (1 - (1 - k) ** 3); return [b.x, b.y, b.w * z, b.h * z, b.turn, b.type, b.seed, k, ...b.c, b.a * (b.type === 0 ? 1 - k : 1)]; }), 12, list.length); };
    const on = this.bits.filter((b) => b.age >= 0);
    const behind = (b: Bit) => b.type === 2 || (b.type >= 8 && b.type < 13);
    bits(on.filter((b) => b.type === 9)); bits(on.filter((b) => behind(b) && b.type !== 9 && !b.front)); this.glass(use, tex);
    shapes(this.shapes); bits(on.filter((b) => b.front || !behind(b))); shapes(this.over);
    if (this.cards.length) { const u = use('card'); tex(0, this.letters); g.uniform1i(u.A, 0); g.uniform2f(u.size, this.w, this.h); g.uniform3fv(u['pal[0]'], INKS); this.many(this.cards.flatMap((k) => [k.x, k.y, k.size, k.wide ?? 1, k.turn ?? 0, LETTERS.indexOf(k.l), k.a ?? 1, k.pal ?? 0, 0, 0, 0, 0]), 12, this.cards.length); }
    g.disable(g.BLEND); this.bare();
    to(this.glow[0]); { const u = use('bright'); tex(0, this.scene.t); g.uniform1i(u.f, 0); g.drawArrays(g.TRIANGLES, 0, 3); }
    const u = use('soft'); g.uniform1i(u.f, 0);
    for (const r of [1, 2.2]) { to(this.glow[1]); tex(0, this.glow[0].t); g.uniform2f(u.d, r / this.glow[0].w, 0); g.drawArrays(g.TRIANGLES, 0, 3); to(this.glow[0]); tex(0, this.glow[1].t); g.uniform2f(u.d, 0, r / this.glow[0].h); g.drawArrays(g.TRIANGLES, 0, 3); }
    to(null); { const u = use('copy'); tex(0, this.scene.t); tex(1, this.glow[0].t); g.uniform1i(u.f, 0); g.uniform1i(u.g, 1); g.uniform1f(u.k, 0.3); g.drawArrays(g.TRIANGLES, 0, 3); }
  }
}

// ======== tomato ========
export function tomato(seed: number, s: Stage, size = 1): Act {
  const r = chances(seed), { w, h, u } = s, K = u * size;
  const from = { x: r(0.15, 0.85) * w, y: h * 1.16 }, at = { x: clamp(from.x / w + r(-0.3, 0.3), 0.2, 0.8) * w, y: r(0.24, 0.5) * h };
  const FLY = 0.46, STOP = 0.055, HIT = FLY + STOP, spin = r(0, 1) < 0.5 ? -1 : 1, roll0 = r(0, TAU);
  const where = (q: number) => ({ x: mix(from.x, at.x, q), y: mix(from.y, at.y, q) - Math.sin(q * Math.PI) * 0.16 * h });
  const lean = Math.atan2(at.y - from.y, at.x - from.x);
  // The splash: a heavy middle, arms that end in a bead, and loose drops, more of them on the far side of the throw.
  type P = { a: number; d: number; rx: number; ry: number; w: number; pulp: number; late: number; fat: number };
  const ps: P[] = [];
  const far = (a: number) => 1 + 0.38 * Math.cos(a - lean);
  for (let i = 0; i < 60; i++) { const a = r(0, TAU), d = Math.sqrt(r()) * 84 * far(a), z = r(17, 38) * (1 - d / 220); ps.push({ a, d, rx: z, ry: z, w: r(0.5, 1), pulp: clamp(1.15 - d / 95), late: r(0, 0.02), fat: 1 }); }
  for (let i = 0; i < 9; i++) { const a = r(0, TAU), d = r(12, 74), z = r(17, 27); ps.push({ a, d, rx: z, ry: z, w: r(1.6, 2.8), pulp: r(0.2, 1), late: 0, fat: 1 }); }
  const arms = 12 + Math.floor(r(0, 4));
  for (let j = 0; j < arms; j++) {
    const a0 = ((j + r(-0.45, 0.45)) / arms) * TAU, long = (r() < 0.38 ? r(150, 250) : r(95, 145)) * far(a0), fat = r(1.0, 1.9), bend = r(-0.16, 0.16), n = Math.round(long / 6.5), cut = r() < 0.5 ? r(0.66, 0.86) : 2;
    for (let i = 2; i <= n; i++) { const q = i / n; if (q > cut && q < cut + 0.1) continue; const z = (25 * (1 - q) ** 1.5 + 4.8 + 1.6 * Math.sin(i * 1.7 + j)) * fat; ps.push({ a: a0 + bend * q * q, d: q * long, rx: z * 1.5, ry: z, w: 0.62, pulp: 0.25 * (1 - q), late: 0, fat: 1 }); }
    const z = r(8, 14.5) * fat; ps.push({ a: a0 + bend, d: long * 1.01, rx: z * 1.25, ry: z, w: 1.15, pulp: 0, late: 0, fat: 1 });
    if (r() < 0.75) { const e = r(5, 9) * fat; ps.push({ a: a0 + bend * 1.1, d: long * r(1.14, 1.5), rx: e * r(1.2, 2), ry: e, w: 1.2, pulp: 0, late: 0, fat: 1 }); }
  }
  for (let i = 0; i < 20; i++) { const a = r(0, TAU), e = r(5, 11); ps.push({ a, d: r(130, 330) * far(a), rx: e * r(1, 2.3), ry: e, w: 1.25, pulp: 0, late: r(0, 0.03), fat: 1 }); }
  // What runs down afterwards.
  const runs = Array.from({ length: 6 }, () => { const a = r(0.05, Math.PI - 0.05); return { x: Math.cos(a) * r(30, 112), y: Math.sin(a) * r(40, 84), v: r(110, 260), z: r(12, 19), wob: r(0, TAU), late: r(0.18, 0.7), len: 0, max: r(90, 290), trail: [] as { y: number; z: number; x: number }[] }; });
  const seeds = Array.from({ length: 11 }, () => { const a = r(0, TAU); return { a, d: r(14, 78) * far(a), t: r(0, TAU), s: r(5, 7) }; });
  let hit = false, dust = 0;
  const LIFE = HIT + 3.4;
  return {
    life: LIFE,
    step(dt, t, s) {
      if (t < FLY) {
        const q = t / FLY, p = where(q); dust += dt;
        while (dust > 0.022) { dust -= 0.022; const z = K * (1 - q * 0.55); s.bit({ x: p.x + r(-36, 36) * z, y: p.y + r(-36, 36) * z, vx: r(-60, 60) * K, vy: r(-30, 90) * K, type: 5, w: r(5, 11) * z, life: r(0.25, 0.55), c: [0.9, 0.06, 0.05], fall: 700 * K, along: false }); if (r() < 0.3) s.bit({ x: p.x + r(-40, 40) * z, y: p.y + r(-40, 40) * z, vx: (p.x - where(q - 0.03).x) * 3, vy: (p.y - where(q - 0.03).y) * 3, type: 1, w: r(60, 150) * z, h: r(3, 7) * z, life: r(0.1, 0.18), c: [1, 0.55, 0.4], a: 0.9, along: true }); }
      }
      if (!hit && t >= FLY) {
        hit = true; s.kick = Math.max(s.kick, Math.min(1, 0.85 * size));
        const far2 = Math.hypot(w, h) * 0.75;
        // Drawn again every other frame, as a hand would.
        for (let i = 0; i < 3; i++) s.bit({ ...at, type: 7, w: far2, life: 0.084, in: i * 0.084, c: i === 1 ? [0.1, 0.01, 0.06] : [1, 0.97, 0.92], a: i === 2 ? 0.5 : 0.8, seed: r() });
        for (let i = 0; i < 2; i++) s.bit({ ...at, type: 4, w: (i ? 330 : 270) * K, life: i ? 0.16 : 0.084, in: i * 0.084, c: [1, i ? 0.24 : 0.5, 0.14], turn: r(0, TAU), seed: r() });
        s.bit({ ...at, type: 3, w: 120 * K, grow: 2.4, life: 0.34, c: [1, 0.93, 0.85], a: 0.95, in: 0.1, seed: r() });
        for (let i = 0; i < 16; i++) { const a = r(0, TAU), v = r(900, 2300) * K * far(a); s.bit({ x: at.x, y: at.y, vx: Math.cos(a) * v, vy: Math.sin(a) * v, type: 1, w: r(34, 84) * K, h: r(4, 8.5) * K, life: r(0.18, 0.34), drag: 5, c: [1, r(0.35, 0.7), 0.25], along: true, in: 0.1 }); }
        for (let i = 0; i < 17; i++) { const a = r(0, TAU), v = r(300, 1050) * K; s.bit({ x: at.x, y: at.y, vx: Math.cos(a) * v, vy: Math.sin(a) * v - 200 * K, type: 5, w: r(5, 15) * K, grow: r(0, 0.9), life: r(0.6, 1.2), drag: 1.4, fall: 1350 * K, c: [0.93, 0.10, 0.11], in: STOP }); }
        for (let i = 0; i < 9; i++) { const a = (i / 9) * TAU + r(-0.3, 0.3), v = r(420, 820) * K; s.bit({ x: at.x + Math.cos(a) * 60 * K, y: at.y + Math.sin(a) * 60 * K, vx: Math.cos(a) * v, vy: Math.sin(a) * v, type: 2, w: r(42, 84) * K, grow: 0.5, life: r(0.42, 0.66), drag: 5.5, turn: r(0, 1), c: [1, 0.80, 0.76], a: 1, seed: r(), in: 0.1 }); }
        for (let i = 0; i < 4; i++) { const a = r(0, TAU), v = r(120, 250); s.bit({ x: at.x + Math.cos(a) * v * K, y: at.y + Math.sin(a) * v * 0.8 * K, type: 6, w: r(20, 40) * K, life: r(0.3, 0.45), c: [1, 0.86, 0.5], in: r(0.25, 1.1) }); }
      }
      const a = t - HIT;
      if (a > 0) for (const d of runs) {
        if (a < d.late || d.len >= d.max) continue;
        // It holds on, then lets go.
        const v = d.v * Math.max(0.06, 0.55 + 0.75 * Math.sin(a * 4.3 + d.wob) * Math.sin(a * 1.9 + d.wob * 2)) * (1 - 0.72 * (d.len / d.max)); d.len += v * dt;
        const last = d.trail.at(-1); if (!last || d.len - last.y > 3.4) d.trail.push({ y: d.len, x: Math.sin(d.len * 0.045 + d.wob) * 2.4, z: d.z * (0.62 + 0.2 * Math.sin(d.len * 0.21 + d.wob)) });
      }
    },
    draw(t, s) {
      if (t < HIT) {
        const q = clamp(t / FLY), p = where(q), b = where(Math.max(0, q - 0.05)), way = Math.atan2(p.y - b.y, p.x - b.x), z = mix(150, 62, 1 - (1 - q) ** 1.7) * K, flat = t > FLY;
        // A ghost or two behind it, then the thing itself; for a moment it is a pancake.
        if (!flat) for (let i = 3; i > 0; i--) { const k = q - i * 0.028; if (k > 0) { const g = where(k); s.shapes.push({ ...g, size: z * (1 + i * 0.03), stretch: 1.25, roll: roll0 + t * 3 * spin, way, frame: Math.floor((((t - i * 0.012) * 2.6 * spin + 9) % 1) * 32), a: 0.3, heat: 0, blur: 0 }); } }
        s.shapes.push({ ...p, size: z * (flat ? 1.34 : 1), stretch: flat ? 0.8 : 1.13, roll: roll0 + Math.min(t, FLY) * 3 * spin, way: flat ? Math.PI / 2 : way, frame: Math.floor(((Math.min(t, FLY) * 2.6 * spin + 9) % 1) * 32) % 32, a: 1, heat: flat ? 1 : 0, blur: 0 });
        return;
      }
      const a = t - HIT, open = 1 - Math.exp(-a * 17) * Math.cos(a * 9), gone = clamp((t - (LIFE - 0.95)) / 0.95), sag = soft(a / 3) * 20;
      for (const p of ps) {
        const late = Math.max(0, a - p.late), o = p.d > 60 ? 1 - Math.exp(-late * 15) + 0.05 * Math.exp(-late * 7) * Math.sin(late * 30) : open, d = p.d * o * K, heavy = (p.w > 1 ? soft((a - 0.3) / 2.4) * p.ry * 0.9 : sag * clamp(1.1 - p.d / 110)) * K;
        // While they fly they are long, then they pull themselves round.
        const fly = Math.exp(-late * 13);
        s.drops.push({ x: at.x + Math.cos(p.a) * d, y: at.y + Math.sin(p.a) * d + heavy, rx: p.rx * K * (1 + 1.5 * fly), ry: p.ry * K * (1 - 0.35 * fly), w: p.w, pulp: p.pulp, turn: p.a, gone });
      }
      for (const d of runs) {
        if (a < d.late) continue;
        const x = at.x + d.x * K, y = at.y + d.y * K;
        for (const k of d.trail) s.drops.push({ x: x + k.x * K, y: y + k.y * K, rx: k.z * K * 0.92, ry: k.z * K * 1.25, w: 0.52, pulp: 0, turn: 0, gone });
        const on = soft((a - d.late) / 0.3), e = d.z * 1.32 * on * K, tx = (d.trail.at(-1)?.x ?? 0) * K; s.drops.push({ x: x + tx, y: y + d.len * K, rx: e, ry: e * 1.5, w: 1.25, pulp: 0, turn: 0, gone });
      }
      const fade = 1 - soft(gone * 1.7), o = 1 - Math.exp(-a * 12);
      for (const k of seeds) s.over.push({ x: at.x + Math.cos(k.a) * k.d * o * K, y: at.y + (Math.sin(k.a) * k.d * o + sag) * K, size: k.s * 1.9 * K, stretch: 1, roll: k.t, way: 0, frame: 56, a: fade, heat: 0.12, blur: 0 });
    },
  };
}

// ======== popcorn ========
export function popcorn(seed: number, s: Stage, size = 1): Act {
  const r = chances(seed), { w, h, u } = s, K = u * size, x0 = r(0.18, 0.82) * w, G = 1.62 * h;
  const bits = Array.from({ length: 19 }, (_, i) => {
    const near = i < 3 ? r(1.5, 2.1) : r(0.62, 1.25), top = i < 3 ? r(0.55, 0.85) : r(0.34, 0.93);
    return { near, x: x0 + r(-34, 34) * K, y: h + 26 * K, vx: r(-0.3, 0.3) * w * (0.6 + near * 0.4), vy: -Math.sqrt(2 * G * top * h), late: r(0, 0.34), pop: r(0.14, 0.8), done: 0, kind: Math.floor(r(0, 3)), turn: r(0, 8), spin: r(0.5, 1.5) * (r() < 0.5 ? -1 : 1), roll: r(0, TAU), rolls: r(-3, 3), size: r(37, 48), sq: 0, hops: 0 };
  }).sort((a, b) => a.near - b.near);
  let lit = false;
  return {
    life: 3.1,
    step(dt, t, s) {
      if (!lit) {
        lit = true;
        s.bit({ x: x0, y: h, type: 0, w: 360 * K, life: 0.55, c: [1, 0.62, 0.2], a: 0.7 });
        for (let i = 0; i < 14; i++) { const a = r(-2.5, -0.64), v = r(500, 1500) * K; s.bit({ x: x0 + r(-30, 30) * K, y: h, vx: Math.cos(a) * v, vy: Math.sin(a) * v, type: 1, w: r(24, 60) * K, h: r(3, 6) * K, life: r(0.25, 0.5), drag: 2.4, fall: 700 * K, c: [1, r(0.62, 0.85), 0.3], along: true }); }
      }
      for (const b of bits) {
        const a = t - b.late; if (a < 0) continue;
        b.vy += G * dt; b.vx *= Math.exp(-0.35 * dt); b.x += b.vx * dt; b.y += b.vy * dt; b.roll += b.rolls * dt; b.turn += b.spin * 8 * dt; b.sq *= Math.exp(-7 * dt);
        if (!b.done && a > b.pop) {
          b.done = t; b.vy -= 0.24 * h; b.vx += r(-0.06, 0.06) * w; b.spin *= 1.7; const z = b.near * K;
          // It pops: a flash, a little steam, butter and salt.
          s.bit({ x: b.x, y: b.y, type: 4, w: 84 * Math.min(z, 1.3 * K), life: 0.125, grow: 0.3, c: [1, 0.66, 0.12], turn: r(0, TAU), seed: r() });
          s.bit({ x: b.x, y: b.y, type: 0, w: 95 * Math.min(z, 1.2 * K), life: 0.2, c: [1, 0.55, 0.16], a: 0.2 });
          s.bit({ x: b.x, y: b.y, type: 3, w: 34 * z, grow: 1.5, life: 0.25, c: [1, 0.95, 0.75], a: b.near < 1.4 && r() < 0.5 ? 0.9 : 0, seed: r(), in: 0.04 });
          for (let i = 0; i < 3; i++) { const q = r(0, TAU), v = r(90, 260) * Math.min(z, 1.3 * K); s.bit({ x: b.x, y: b.y, vx: Math.cos(q) * v, vy: Math.sin(q) * v - 30 * z, type: 2, w: r(17, 30) * Math.min(z, 1.3 * K), grow: 0.5, life: r(0.34, 0.56), drag: 4, turn: r(0, 1), c: [1, 0.95, 0.86], seed: r() }); }
          if (r() < 0.6) s.bit({ x: b.x + r(-50, 50) * K, y: b.y + r(-50, 50) * K, type: 6, w: r(14, 26) * K, life: 0.34, c: [1, 0.85, 0.35], in: r(0.1, 0.3) });
          for (let i = 0; i < 5; i++) { const q = r(0, TAU), v = r(260, 760) * Math.min(z, 1.3 * K); s.bit({ x: b.x, y: b.y, vx: Math.cos(q) * v, vy: Math.sin(q) * v, type: 1, w: r(13, 30) * K, h: r(2.2, 4.2) * K, life: r(0.16, 0.34), drag: 3, fall: 500 * K, c: [1, r(0.7, 0.92), 0.4], along: true }); }
        }
        // Off the edge of the screen once, like off a seat in front.
        if (b.done && !b.hops && b.vy > 0 && b.y > h - 20 * b.near * K && b.near < 1.5) { b.hops = 1; b.vy *= -0.34; b.sq = 1; b.spin *= 0.6; }
      }
    },
    draw(t, s) {
      for (const b of bits) {
        const a = t - b.late; if (a < 0) continue;
        const z = b.near * K, fast = Math.hypot(b.vx, b.vy) / (900 * K), way = Math.atan2(b.vy, b.vx), blur = 0, end = 1 - soft((t - 2.75) / 0.35);
        if (!b.done) { s.shapes.push({ x: b.x, y: b.y, size: 19 * z, stretch: 1 + Math.min(0.7, fast * 0.5), roll: b.roll, way, frame: 56 + (Math.floor(Math.abs(b.turn)) % 4), a: 1, heat: a > b.pop - 0.05 ? 1 : 0, blur }); continue; }
        const k = t - b.done, grow = 1 - Math.exp(-k * 15) * Math.cos(k * 24), f = ((Math.floor(b.turn) % 8) + 8) % 8;
        s.shapes.push({ x: b.x, y: b.y, size: b.size * z * (0.4 + 0.6 * grow), stretch: b.sq > 0.05 ? 1 - 0.28 * b.sq : 1 + Math.min(0.12, fast * 0.06), roll: b.roll, way: b.sq > 0.05 ? Math.PI / 2 : way, frame: 32 + b.kind * 8 + f, a: end, heat: k < 0.05 ? 1 : 0, blur });
      }
    },
  };
}

// ======== more of them ========
/** Comes up past where it stops, and settles. */
const spring = (v: number) => (v <= 0 ? 0 : 1 - Math.exp(-7 * v) * Math.cos(12 * v));

// A mask from the theatre pops up and can't stop laughing; every laugh throws out its letters.
export function laugh(seed: number, s: Stage, size = 1, place?: number): Act {
  const r = chances(seed), { w, h, u } = s, K = u * size, x0 = (place ?? r(0.24, 0.76)) * w, R = 122 * K, LIFE = 2.7, BEAT = 0.25;
  type L = { x: number; y: number; vx: number; vy: number; l: string; size: number; turn: number; t: number };
  const out: L[] = []; let beat = -1;
  const pop = (t: number) => spring(t * 1.5) * (1 - soft((t - LIFE + 0.35) / 0.3)), y = (t: number) => h + R * 1.1 - pop(t) * R * 1.95;
  return {
    life: LIFE,
    step(dt, t, s) {
      const b = Math.floor((t - 0.28) / BEAT);
      if (b > beat && t < LIFE - 0.75) {
        beat = b; const side = b % 2 ? 1 : -1, a = -Math.PI / 2 + side * [0.95, 0.2, 0.6][(b >> 1) % 3], v = [640, 980, 860][(b >> 1) % 3] * K, ox = x0 + side * R * 0.7, oy = y(t) - R * 0.55, big = r(54, 72) * K, turn = side * r(0.08, 0.34);
        ['H', 'A'].forEach((l, i) => out.push({ x: ox + (i - 0.5) * big * 1.15, y: oy + (i - 0.5) * turn * big, vx: Math.cos(a) * v, vy: Math.sin(a) * v, l, size: big, turn, t: -i * 0.04 }));
        for (let i = 0; i < 5; i++) { const q = a + r(-0.5, 0.5), v = r(700, 1300) * K; s.bit({ x: ox, y: oy, vx: Math.cos(q) * v, vy: Math.sin(q) * v, type: 1, w: r(26, 52) * K, h: r(4, 7) * K, life: r(0.14, 0.24), drag: 4, c: [1, 0.78, 0.2], along: true }); }
        for (const k of [-1, 1]) s.bit({ x: x0 + k * R * 0.62, y: y(t) - R * 0.12, vx: k * r(240, 480) * K, vy: -r(320, 560) * K, type: 5, w: r(9, 15) * K, life: 0.8, fall: 1500 * K, c: [0.35, 0.75, 1] });
        s.kick = Math.max(s.kick, 0.1 * size);
      }
      for (const l of out) { l.t += dt; const k = Math.exp(-3.2 * dt); l.vx *= k; l.vy *= k; l.x += l.vx * dt; l.y += l.vy * dt; }
    },
    draw(t, s) {
      const q = Math.max(0, t - 0.28) / BEAT, bob = Math.abs(Math.sin(q * Math.PI)), lean = Math.sin(q * Math.PI * 0.5 + 0.6) * 0.17, f = [0, 1, 2, 3, 2, 1][Math.floor(q * 1.5) % 6];
      s.shapes.push({ x: x0, y: y(t) - bob * R * 0.13, size: R, stretch: 0.96 + bob * 0.09, roll: -lean, way: Math.PI / 2, frame: 100 + f, a: 1, heat: 0, blur: 0 });
      for (const l of out) { if (l.t < 0 || l.t > 0.95) continue; const jig = Math.sin(Math.floor(l.t * 12) * 2.4) * 0.05; s.cards.push({ x: l.x, y: l.y, l: l.l, size: l.size * (0.35 + 0.65 * spring(l.t * 3)) * (1 - 0.9 * soft((l.t - 0.75) / 0.2)), turn: l.turn + jig, pal: 0 }); }
    },
  };
}

// The cut-in: two eyes that can't believe it, and the marks that go with them.
export function gasp(seed: number, s: Stage, size = 1): Act {
  const r = chances(seed), { w, h, u } = s, LIFE = 2, high = Math.min(h * 0.2, 142 * u) * Math.min(size, 1.35), y = h * r(0.62, 0.7), way = r() < 0.5 ? -1 : 1, x = w / 2;
  const turn = way * 0.055; let begun = false;
  return {
    life: LIFE,
    step(_, t, s) {
      if (begun || t < 0.05) return; begun = true; s.kick = Math.max(s.kick, 0.5 * size);
      s.bit({ x, y, type: 7, w: Math.hypot(w, h) * 0.75, life: 0.3, c: [0.08, 0.03, 0.2], a: 0.75, seed: r() });
      s.bit({ x, y, type: 10, w: w * 0.56, h: high, life: LIFE - 0.1, turn, c: [(w * 0.56) / high, 0, 0], seed: r() });
    },
    draw(t, s) {
      const a = t - 0.28; if (a < 0) return;
      const e = 1 - soft((t - LIFE + 0.28) / 0.15), jig = Math.sin(Math.floor(t * 12) * 2.1) * 0.05, cx = way > 0 ? w * 0.80 : w * 0.20;
      for (const [i, l] of ['!', '?'].entries()) { const k = spring((a - i * 0.08) * 2.4) * e; if (k > 0.02) s.cards.push({ x: cx + (i - 0.5) * 76 * u * size, y: y - high * 1.35 - (i ? 8 : 0) * u, l, size: 92 * u * Math.min(size, 1.5) * k, turn: 0.1 + jig + i * 0.14, pal: 2 }); }
    },
  };
}

// The other mask, and everything it has in it.
export function tears(seed: number, s: Stage, size = 1, flood = false): Act {
  const r = chances(seed), { w, h, u } = s, K = u * size, x0 = (flood ? 0.5 : r(0.28, 0.72)) * w, R = 118 * K, LIFE = flood ? 4.6 : 3.4, END = LIFE - 1.05;
  type T = { x: number; y: number; vx: number; vy: number; z: number; t: number };
  let jet: T[] = [], due = 0;
  const pop = (t: number) => spring(t * 1.4) * (1 - soft((t - LIFE + 0.5) / 0.35)), y = (t: number) => h + R * 1.1 - pop(t) * R * 1.9, G = 1750 * K;
  const pool = Array.from({ length: flood ? 34 : 15 }, (_, i, { length: n } = { length: flood ? 34 : 15 }) => ({ x: flood ? (i / (n - 1)) * w : x0 + ((i / (n - 1)) * 2 - 1) * 330 * K, k: flood ? 1 : Math.sin((i / (n - 1)) * Math.PI), off: r(0, TAU) }));
  return {
    life: LIFE,
    step(dt, t, s) {
      if (t > 0.34 && t < END) { due += dt; while (due > 1 / 110) { due -= 1 / 110; const pulse = 0.82 + 0.18 * Math.sin(t * 15); for (const k of [-1, 1]) { const v = r(0.95, 1.05) * pulse; jet.push({ x: x0 + k * R * 0.36, y: y(t) - R * 0.02, vx: k * 330 * K * v * (flood ? 1.5 : 1), vy: -760 * K * v, z: r(13, 17) * K, t: 0 }); } } }
      for (const d of jet) {
        d.t += dt; d.vy += G * dt; d.x += d.vx * dt; d.y += d.vy * dt;
        if (d.y > h - 8 * K && d.vy > 0) { d.t = 99; if (r() < 0.22) s.bit({ x: d.x, y: h - 14 * K, vx: r(-260, 260) * K, vy: -r(180, 560) * K, type: 5, w: r(5, 11) * K, life: 0.6, fall: 1600 * K, c: [0.35, 0.75, 1] }); }
      }
      jet = jet.filter((d) => d.t < 2);
    },
    draw(t, s) {
      const sob = Math.sin(t * 21) * 0.5 + 0.5;
      s.over.push({ x: x0 + Math.sin(t * 42) * 2.4 * K, y: y(t) + sob * 6 * K, size: R, stretch: 1 - 0.03 * sob, roll: Math.sin(t * 5) * 0.07, way: Math.PI / 2, frame: 105 + (Math.floor(t * 4) % 2), a: 1, heat: 0, blur: 0 });
      const level = (flood ? 78 : 30) * K * soft((t - 0.9) / (flood ? 1.7 : 1)) * (1 - soft((t - END - 0.15) / 0.8));
      for (const d of jet) { const v = Math.hypot(d.vx, d.vy); s.drops.push({ x: d.x, y: d.y, rx: d.z * (1.2 + v / (800 * K)), ry: d.z, w: 0.62, pulp: -1, turn: Math.atan2(d.vy, d.vx), gone: 0 }); }
      if (level > 1) for (const p of pool) s.drops.push({ x: p.x, y: h + 6 * K, rx: (flood ? w / 15 : 62 * K), ry: Math.max(2, level * 1.9 * (0.35 + 0.65 * p.k) + Math.sin(t * 7 + p.off) * level * 0.22), w: 1, pulp: -1, turn: 0, gone: 0 });
    },
  };
}

// Roses onto the stage, and the petals that come loose.
export function bravo(seed: number, s: Stage, size = 1, all = false): Act {
  const r = chances(seed), { w, h, u } = s, K = u * size, x0 = (all ? 0.5 : r(0.28, 0.72)) * w, G = 1.5 * h, LIFE = all ? 4.4 : 3.3;
  const roses = Array.from({ length: all ? 22 : 5 }, (_, i) => ({ x: all ? r(0.04, 0.96) * w : x0 + (i - 2) * 112 * K + r(-20, 20) * K, late: all ? r(0, 1.9) : i * 0.11 + r(0, 0.05), top: r(0.52, 0.86) * h, vx: r(-0.1, 0.1) * w, size: r(104, 132) * K, turn: r(-0.5, 0.5), spin: r(1.6, 3.6) * (r() < 0.5 ? -1 : 1), frame: 108 + Math.floor(r(0, 4)), burst: false }));
  const word = [...'BRAVO!'];
  return {
    life: LIFE,
    step(_, t, s) {
      for (const b of roses) {
        const a = t - b.late, v0 = Math.sqrt(2 * G * b.top);
        if (b.burst || a < v0 / G - 0.05) continue;
        b.burst = true; const x = b.x + b.vx * a, y = h + 60 * K - v0 * a + 0.5 * G * a * a;
        // At the top it gives off a ring of petals.
        s.bit({ x, y, type: 3, w: 58 * K, grow: 1, life: 0.26, c: [1, 0.86, 0.9], a: 0.9, seed: r() });
        for (let i = 0; i < 11; i++) { const q = r(0, TAU), v = r(160, 520) * K, z = r(11, 20) * K; s.bit({ x, y, vx: Math.cos(q) * v, vy: Math.sin(q) * v - 60 * K, type: 14, w: z, h: z * 1.3, drag: 2.6, fall: 260 * K, life: r(1, 1.8), turn: r(0, TAU), spin: r(-3, 3), c: [1, r(0.42, 0.62), r(0.58, 0.7)], seed: r() }); }
        for (let i = 0; i < 2; i++) s.bit({ x: x + r(-90, 90) * K, y: y + r(-80, 80) * K, type: 6, w: r(20, 38) * K, life: 0.4, c: [1, 0.88, 0.5], in: r(0.05, 0.4) });
      }
    },
    draw(t, s) {
      for (const b of roses) { const a = t - b.late; if (a < 0) continue; const y = h + 60 * K - Math.sqrt(2 * G * b.top) * a + 0.5 * G * a * a; if (y < h + 130 * K) s.shapes.push({ x: b.x + b.vx * a, y, size: b.size, stretch: 1, roll: b.turn + b.spin * a, way: 0, frame: b.frame, a: 1, heat: 0, blur: 0 }); }
      const z = (all ? 86 : 52) * u * Math.min(1.2, size), cx = clamp(x0, z * 5.3, w - z * 5.3);
      word.forEach((l, i) => { const a = t - 0.35 - i * 0.07, k = spring(a * 2) * (1 - soft((t - LIFE + 0.8) / 0.2)); if (a > 0 && k > 0.02) s.cards.push({ x: cx + (i - 2.5) * z * 1.5 * (w < 560 ? 0.9 : 1), y: h * 0.27 + Math.abs(i - 2.5) * z * 0.1 - Math.abs(Math.sin(a * 5)) * z * 0.16, l, size: z * k, turn: (i - 2.5) * 0.06 + Math.sin(Math.floor(t * 12) * 1.9 + i) * 0.035, pal: 3 }); });
    },
  };
}

// The usher's torch finds the one who is talking.
export function hush(seed: number, s: Stage, size = 1, all = false): Act {
  const r = chances(seed), { w, h, u } = s, K = u * size, LIFE = 2.7;
  const lamps = Array.from({ length: all ? 4 : 1 }, (_, i) => { const from = all ? (i + 0.5) / 4 : r(0, 1) < 0.5 ? r(0.1, 0.28) : r(0.72, 0.9); return { from: from * w, to: (all ? 0.5 : clamp(1 - from + r(-0.1, 0.1), 0.34, 0.66)) * w, late: i * 0.1, off: r(0, TAU) }; });
  const ty = h * 0.4; let marked = false;
  const aim = (l: (typeof lamps)[0], t: number) => { const k = soft((t - l.late - 0.1) / 0.75), q = Math.sin((t - l.late) * 7 + l.off) * (1 - k); return { x: l.to + q * 0.22 * w, y: ty + Math.cos((t - l.late) * 6) * (1 - k) * 0.16 * h }; };
  return {
    life: LIFE,
    step(_, t, s) {
      const x = lamps[0].to;
      if (t > 0.9 && !marked) {
        marked = true; s.kick = Math.max(s.kick, 0.35 * size);
        s.bit({ x: x + (all ? 300 : 205) * K, y: ty - 92 * K, type: 13, w: 50 * K, life: 1.35, turn: 0.2, c: [1, 0.2, 0.22], front: true });
        for (let i = 0; i < 18; i++) { const a = (i / 18) * TAU + r(-0.1, 0.1), d = r(190, 220) * K; s.bit({ x: x + Math.cos(a) * d * 1.25, y: ty + Math.sin(a) * d * 0.72, vx: Math.cos(a) * 320 * K, vy: Math.sin(a) * 240 * K, type: 1, w: r(28, 60) * K, h: r(4, 7) * K, life: r(0.18, 0.28), drag: 3, c: [1, 0.9, 0.55], along: true }); }
      }
      for (const l of lamps) {
        const a = t - l.late; if (a < 0.14 || t > LIFE - 0.22) continue;
        // The light is drawn anew every time, from where the lamp is now.
        const p = aim(l, t), fx = l.from, fy = h - 64 * K, d = Math.hypot(p.x - fx, p.y - fy), way = Math.atan2(p.y - fy, p.x - fx), sx = fx + Math.cos(way) * 78 * K, sy = fy + Math.sin(way) * 78 * K, half = (d - 78 * K) / 2, al = all ? 0.55 : 1;
        s.bit({ x: sx + Math.cos(way) * half, y: sy + Math.sin(way) * half, type: 11, w: half, h: 128 * K, turn: way, life: 0.009, c: [half, 128 * K, 205 * K], a: al });
        s.bit({ x: p.x, y: p.y, type: 12, w: 205 * K, h: 138 * K, life: 0.009, c: [1, 0.96, 0.72], a: al });
      }
    },
    draw(t, s) {
      const end = 1 - soft((t - LIFE + 0.3) / 0.25);
      for (const l of lamps) { const a = t - l.late; if (a < 0) continue; const p = aim(l, t), up = spring(a * 2) * end, fy = h - 64 * K, way = Math.atan2(p.y - fy, p.x - l.from); s.over.push({ x: l.from, y: fy + (1 - up) * 190 * K, size: 96 * K, stretch: 1, roll: way + Math.PI / 2, way: 0, frame: 115, a: 1, heat: 0, blur: 0 }); }
      const word = [...(all ? 'SHHHHH!' : 'SHHH!')], z = (all ? 74 : 50) * K, n = word.length;
      word.forEach((l, i) => { const a = t - 0.9 - i * 0.045, k = spring(a * 2.4) * end; if (a > 0 && k > 0.02) s.cards.push({ x: lamps[0].to + (i - (n - 1) / 2) * z * 1.5, y: ty + Math.sin(i * 1.9) * z * 0.1, l, size: z * (1 - (i / n) * 0.18) * k, turn: -0.06 + Math.sin(Math.floor(t * 12) * 2.3 + i * 1.7) * 0.07, pal: 1 }); });
    },
  };
}

// For when the film is that bad: a bomb sticks in the picture, and the picture goes.
export function boom(seed: number, s: Stage): Act {
  const r = chances(seed), { w, h, u } = s, K = u, at = { x: w * r(0.44, 0.56), y: h * r(0.42, 0.5) }, from = { x: w * (r() < 0.5 ? 0.12 : 0.88), y: h * 1.2 }, FLY = 0.5, GO = 1.5, LIFE = 5.2, far = Math.hypot(w, h);
  // Glass breaks along spokes and rings about the place that was hit.
  const S = 15, rings = [0, 0.055, 0.12, 0.21, 0.34, 0.52, 0.8].map((k) => k * far), ang = Array.from({ length: S }, (_, i) => ((i + r(-0.36, 0.36)) / S) * TAU);
  const dot = rings.map((d, j) => ang.map((a) => { const q = d * (j === 6 ? 1.3 : r(0.8, 1.2)), b = a + (j ? r(-0.07, 0.07) : 0); return [at.x + Math.cos(b) * q, at.y + Math.sin(b) * q] as [number, number]; }));
  const list: Piece[] = [];
  for (let j = 1; j < rings.length; j++) for (let i = 0; i < S; i++) {
    const n = (i + 1) % S, quad = j === 1 ? [dot[0][i], dot[1][i], dot[1][n]] : [dot[j - 1][i], dot[j][i], dot[j][n], dot[j - 1][n]];
    // Long pieces break once more.
    const cut = j > 1 && r() < 0.55 ? (r() < 0.5 ? [[quad[0], quad[1], quad[2]], [quad[0], quad[2], quad[3]]] : [[quad[0], quad[1], quad[3]], [quad[1], quad[2], quad[3]]]) : [quad];
    for (const e of cut) {
      const mx = e.reduce((q, p) => q + p[0], 0) / e.length, my = e.reduce((q, p) => q + p[1], 0) / e.length, a = Math.atan2(my - at.y, mx - at.x), d = Math.hypot(mx - at.x, my - at.y), v = r(500, 1250) * K * (1.25 - Math.min(0.9, d / far)), ax = r(0, TAU);
      list.push({ at: [mx, my], mid: [mx, my], go: [Math.cos(a) * v, Math.sin(a) * v - r(60, 360) * K, r(120, 1250) * K * (1.1 - Math.min(0.8, d / far))], axis: [Math.cos(ax), Math.sin(ax)], spin: r(2, 7.5) * (r() < 0.5 ? -1 : 1), edge: e.map((p) => [p[0] - mx, p[1] - my]), far: j });
    }
  }
  let stuck = false, gone = false, beats = 0, fuse = 0; const spin = from.x < at.x ? 1 : -1;
  const where = (q: number) => ({ x: mix(from.x, at.x, q), y: mix(from.y, at.y, q) - Math.sin(q * Math.PI) * 0.2 * h });
  const big = (t: number) => { const a = t - FLY; return t < FLY ? mix(185, 92, 1 - (1 - t / FLY) ** 1.6) : 92 * (1 + 0.16 * Math.max(0, Math.sin((a / 0.3) * TAU)) * Math.min(1, a) + 0.5 * soft((t - GO + 0.2) / 0.2)); };
  const tip = (t: number) => { const p = t < FLY ? where(t / FLY) : at, z = big(t) * K, a = (t < FLY ? (t - FLY) * 9 * spin : Math.sin(t * 34) * 0.04 * (t - FLY)) - 0.0; const x = 0.42 * z, y = -0.8 * z; return { x: p.x + x * Math.cos(a) - y * Math.sin(a), y: p.y + x * Math.sin(a) + y * Math.cos(a) }; };
  return {
    life: LIFE,
    step(dt, t, s) {
      if (!gone && t < GO) {
        fuse += dt;
        while (fuse > 0.03) { fuse -= 0.03; const p = tip(t), q = r(0, TAU), v = r(200, 620) * K; s.bit({ x: p.x, y: p.y, vx: Math.cos(q) * v, vy: Math.sin(q) * v, type: 1, w: r(14, 32) * K, h: r(3, 5) * K, life: r(0.1, 0.22), c: [1, r(0.6, 0.9), 0.25], along: true, front: true }); if (r() < 0.35) s.bit({ x: p.x, y: p.y, type: 4, w: r(20, 30) * K, life: 0.07, c: [1, 0.55, 0.1], turn: r(0, TAU), seed: r(), front: true }); if (r() < 0.25) s.bit({ x: p.x, y: p.y, vx: r(-40, 40) * K, vy: -r(60, 160) * K, type: 2, w: r(10, 17) * K, grow: 0.8, life: 0.6, c: [0.86, 0.82, 0.92], seed: r() }); }
      }
      if (!stuck && t >= FLY) { stuck = true; s.kick = 0.55; for (let i = 0; i < 12; i++) { const q = r(0, TAU), v = r(500, 1300) * K; s.bit({ ...at, vx: Math.cos(q) * v, vy: Math.sin(q) * v, type: 1, w: r(20, 46) * K, h: r(3, 6) * K, life: r(0.14, 0.26), drag: 4, c: [0.75, 0.95, 1], along: true }); } }
      const b = Math.floor((t - FLY) / 0.3); if (stuck && b > beats && t < GO) { beats = b; s.kick = Math.max(s.kick, 0.3 + 0.12 * b); }
      if (!gone && t >= GO) {
        gone = true; s.kick = 1.6; s.grab();
        s.bit({ x: at.x, y: at.y, type: 9, w: far, life: LIFE - GO - 0.5, c: [0, 0, 0], seed: r(), grow: 0 });
        s.bit({ ...at, type: 7, w: far * 0.8, life: 0.13, c: [1, 0.95, 0.85], a: 0.85, seed: r() });
        s.bit({ ...at, type: 4, w: 470 * K, life: 0.17, grow: 0.3, c: [1, 0.5, 0.1], turn: r(0, TAU), seed: r() });
        s.bit({ ...at, type: 3, w: 190 * K, grow: 3.4, life: 0.5, c: [1, 0.95, 0.8], seed: r(), in: 0.06 });
        s.bit({ ...at, type: 3, w: 150 * K, grow: 2.4, life: 0.55, c: [1, 0.7, 0.3], seed: r(), in: 0.17 });
        // The fire: slow and large in the middle, arms of it further out.
        for (let i = 0; i < 13; i++) { const a = r(0, TAU), v = r(0, 620) * K; s.bit({ x: at.x + r(-60, 60) * K, y: at.y + r(-50, 50) * K, vx: Math.cos(a) * v * 1.35, vy: Math.sin(a) * v, type: 8, w: r(130, 230) * K, grow: r(0.5, 0.9), life: r(1.35, 2.3), drag: 2.6, fall: -70 * K, turn: r(-0.4, 0.4), spin: r(-0.3, 0.3), seed: r(), in: r(0, 0.1) }); }
        for (let j = 0; j < 9; j++) { const a = (j / 9) * TAU + r(-0.25, 0.25), v = r(900, 1500) * K; for (let i = 0; i < 4; i++) s.bit({ ...at, vx: Math.cos(a) * v * (1 - i * 0.2), vy: Math.sin(a) * v * (1 - i * 0.2), type: 8, w: (82 - i * -14) * K * r(0.8, 1.1), grow: 0.5, life: r(0.9, 1.5), drag: 2.3, fall: 130 * K, turn: r(0, 1), seed: r(), in: 0.03 + i * 0.03 }); }
        for (let i = 0; i < 46; i++) { const a = r(0, TAU), v = r(700, 2600) * K; s.bit({ ...at, vx: Math.cos(a) * v, vy: Math.sin(a) * v, type: 1, w: r(30, 95) * K, h: r(4, 9) * K, life: r(0.3, 0.8), drag: 2.4, fall: 500 * K, c: [1, r(0.5, 0.85), 0.2], along: true }); }
        for (let i = 0; i < 26; i++) s.bit({ x: r(0, w), y: r(0.3, 1) * h, vx: r(-50, 50) * K, vy: -r(50, 190) * K, type: 1, w: r(5, 10) * K, h: r(3, 5) * K, life: r(0.6, 1.3), c: [1, 0.6, 0.2], in: r(0.6, 1.9), along: true });
        for (let i = 0; i < 12; i++) s.bit({ x: r(0, 1) * w, y: h * r(0.75, 1.05), vx: r(-60, 60) * K, vy: -r(60, 190) * K, type: 2, w: r(70, 130) * K, grow: 0.7, life: r(1.2, 1.9), drag: 0.6, c: [0.62, 0.56, 0.72], seed: r(), in: r(0.9, 1.6) });
      }
      if (gone && t < GO + 0.9) s.kick = Math.max(s.kick, 0.75 * (1 - (t - GO) / 0.9));
    },
    draw(t, s) {
      if (t < GO) {
        const p = t < FLY ? where(t / FLY) : at, z = big(t) * K;
        if (t >= FLY) s.pieces.push({ list, a: 0, reach: 1 + Math.floor((t - FLY) / 0.3) * 1.4 + (t > GO - 0.12 ? 3 : 0) });
        s.over.push({ ...p, size: z, stretch: 1, roll: t < FLY ? (t - FLY) * 9 * spin : Math.sin(t * 34) * 0.04 * (t - FLY), way: 0, frame: 112, a: 1, heat: t > GO - 0.085 ? 1 : 0, blur: 0 });
        return;
      }
      const a = t - GO; if (a < 1.25) s.pieces.push({ list, a: Math.max(0.03, a), reach: 99 });
      const word = [...'KABOOM!'], z = Math.min(104 * u, w / 11.5), e = 1 - soft((a - 1.35) / 0.18);
      word.forEach((l, i) => { const b = a - 0.2 - i * 0.025, k = (1 + 1.2 * Math.exp(-b * 13)) * e; if (b > 0 && e > 0.02) s.cards.push({ x: w / 2 + (i - 3) * z * 1.52, y: h * 0.47 - (i - 3) * z * 0.16 + Math.cos(i * 2.2) * z * 0.12, l, size: z * k * (i === 3 || i === 4 ? 1.16 : 1), turn: -0.1 + (i - 3) * 0.045 + Math.sin(Math.floor(t * 12) * 2.3 + i * 1.7) * 0.05, pal: 0 }); });
    },
  };
}
