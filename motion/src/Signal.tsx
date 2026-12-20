import React from 'react';
import {AbsoluteFill, Img, staticFile, useCurrentFrame, useVideoConfig, interpolate, Easing} from 'remotion';
import {body,display,persian} from './theme';

const blue='#60efff',mint='#84ffce',lav='#bbadff',ink='#0b1330',snow='#f2f6ff';
const enter=(t:number,d=0,n=20)=>interpolate(t,[d,n+d],[0,1],{extrapolateRight:'clamp',extrapolateLeft:'clamp',easing:Easing.bezier(.22,1,.36,1)});
const abs:React.CSSProperties={position:'absolute'};
const mono:React.CSSProperties={fontFamily:body,fontSize:23,letterSpacing:3,fontWeight:700};
const head:React.CSSProperties={fontFamily:display,fontWeight:800,lineHeight:.99,letterSpacing:-5};
const BG=({paper=false}:{paper?:boolean})=><AbsoluteFill style={{background:paper?
'radial-gradient(ellipse at 82% 60%,#c3cbff, transparent 54%),linear-gradient(135deg,#f9fcff,#e1eeff)':
'radial-gradient(ellipse at 87% 67%, #2c2063, transparent 51%), radial-gradient(ellipse at 66% 32%, #0f3963, transparent 51%),linear-gradient(125deg,#050a17,#0c1730)'}}/>;

// A ribbon formed by the superposition of two travelling waves.
const Ribbon=({t,paper=false,amp=1}:{t:number;paper?:boolean;amp?:number})=>
 <svg width="100%" height="100%" viewBox="0 0 1920 1080" preserveAspectRatio="none" style={{...abs,inset:0}}>
 {Array.from({length:25},(_,i)=>{
 const a=i/24;
 const p=Array.from({length:151},(_,k)=>{
 const x=k/150, z=x*11-a*2.4+t*.038;
 const y=763-x*280+amp*(.08+.92*Math.sin(Math.PI*x*.83)**2)*(215*Math.sin(z)+115*Math.cos(z*1.53-a+t*.022))+a*140;
 return (x*1920).toFixed(1)+','+y.toFixed(1)
 }).join(' ');
 return <polyline key={i} points={p} fill="none" stroke={paper?'#4757dd':i<12?blue:lav} strokeWidth={i===0?3:1.45} opacity={i===0?.75:.12+.17*a}/>
 })}
 </svg>;
const Orbit=({frame,x,y,w}:{frame:number;x:number;y:number;w:number})=>
 <Img src={staticFile('orbit/'+Math.round(Math.min(215,Math.max(0,frame)))+'.png')} style={{...abs,left:x,top:y,width:w,filter:'drop-shadow(2px 42px 34px #030c2855)'}}/>;
const Screen=({name,x,y,w,tilt=0}:{name:string;x:number;y:number;w:number;tilt?:number})=>
 <div style={{...abs,left:x,top:y,width:w,transform:'perspective(2400px) rotateY('+tilt+'deg)',borderRadius:22,padding:6,background:'linear-gradient(140deg,#9de3ff99,#5861c947,#b7b7ff77)',boxShadow:'0 34px 85px #02081766'}}>
 <Img src={staticFile('screen-'+name+'.jpg')} style={{display:'block',width:'100%',borderRadius:17}}/></div>;
const Mark=({paper=false}:{paper?:boolean})=>
 <div style={{...abs,left:94,top:74,display:'flex',alignItems:'center',gap:17,fontFamily:body,fontWeight:700,letterSpacing:-1,fontSize:32,color:paper?ink:snow}}><Img src={staticFile('icon.png')} width={66} height={66}/>DualSense Studio</div>;
export const Banner=({paper=false,fa=false}:{paper?:boolean;fa?:boolean})=>
 <AbsoluteFill style={{color:paper?ink:snow,overflow:'hidden'}}>
  <BG paper={paper}/><Ribbon t={66} paper={paper}/>
  <div style={{...abs,inset:0,background:'linear-gradient(90deg,'+(paper?'#f3f8ff':'#070f21')+' 5%,transparent 69%)'}}/>
  <Orbit frame={36} x={891} y={-23} w={670}/>
  <div style={{...abs,top:76,left:85,display:'flex',gap:19,alignItems:'center',...mono,color:paper?'#1d4fd4':mint}}>
  <Img src={staticFile('icon.png')} width={65} height={65}/> WINDOWS   /   USB + BLUETOOTH</div>
  <div style={{...abs,top:175,left:81,...head,fontSize:103}}>DualSense Studio</div>
  <div style={{...abs,left:87,top:313,fontSize:fa?39:38,fontWeight:500,fontFamily:fa?persian:body,letterSpacing:fa?0:-1.1,color:paper?'#334371':'#c2d4f6'}} dir={fa?'rtl':'ltr'}>{fa?'هپتیک، تریگر تطبیقی و ژیروسکوپ':'HD haptics, adaptive triggers & gyro'}</div>
 </AbsoluteFill>;
export const Cover=({fa=false,play=true}:{fa?:boolean;play?:boolean})=>
 <AbsoluteFill style={{color:snow}}>
  <BG/><Ribbon t={22}/><Mark/>
  <Screen name={'studio-'+(fa?'fa':'en')} x={787} y={229} w={1045} tilt={-9}/>
  <div style={{...abs,left:96,top:302,width:620,...head,fontSize:112,...(fa?{fontFamily:persian,letterSpacing:0,fontSize:92,lineHeight:1.45}:{})}} dir={fa?'rtl':'ltr'}>{fa?'کنترل کامل':'Shape the'}<br/><span style={{color:mint}}>{fa?'روی هپتیک':'feedback.'}</span></div>
  {play&&<div style={{...abs,left:fa?297:100,top:683,background:snow,color:ink,borderRadius:82,padding:'25px 45px',display:'flex',alignItems:'center',gap:20,fontSize:36,fontFamily:fa?persian:body,fontWeight:700}}>
  <svg width="32" height="36" viewBox="0 0 32 36"><path fill={ink} d="M2 2 L30 18 L2 34Z"/></svg>{fa?'تماشای ویدیو':'Watch the tour'} <span style={{fontFamily:body,color:'#4b61a4'}}>1:00</span></div>}
 </AbsoluteFill>;
const Bars=({t,x,y,w,col}:{t:number;x:number;y:number;w:number;col:string})=>
 <svg width={w} height={130} style={{...abs,left:x,top:y}}>
 {Array.from({length:62},(_,i)=>{
 const h=5+Math.pow(Math.sin(i*.114+t*.038),2)*48*(1+.72*Math.sin(i*.56-t*.28))*(1+.28*Math.cos(i*.93+t*.19));
 return <rect key={i} fill={col} rx="3" x={i*w/62} y={65-h/2} width={w/84} height={h}/>
 })}</svg>;
const chapters=[
 ['01','DUALSENSE','Feel every','detail.','HD haptics'],
 ['01','WINDOWS','Basic','rumble.','Standard game feedback.'],
 ['02','WINDOWS 10 / 11','DualSense','Studio','USB   /   Bluetooth'],
 ['03','COMPATIBILITY','Choose','your pad.','ViGEmBus required'],
 ['04','HAPTIC STUDIO','Tune each','channel.',''],
 ['05','NATIVE MODE','Plug in.','Play.','USB   /   Supported games'],
 ['06','BLUETOOTH','Virtual USB','bridge.','usbip-win2   +   HidHide'],
 ['07','CONTROLS','Fine-tune','your aim.',''],
 ['08','DUALSENSE EDGE','Two languages.','Four profiles.',''],
 ['09','OPEN SOURCE','DualSense','Studio','Windows x64   /   MIT']
];
export const Shot=({id}:{id:number})=>{
 const f=useCurrentFrame(),{fps,durationInFrames:n}=useVideoConfig();
 const t=f*30/fps, u=f/n, a=enter(t), b=enter(t,4), c=enter(t,8);
 const paper=id===1||id===3||id===5||id===8;
 const [number,chapter,title,second,desc]=chapters[id];
 const accent=paper?'#3851cb':mint;
 const main=paper?ink:snow;
 const dy=(1-a)*65;
 const pic=id===4||id===7;
 return <AbsoluteFill style={{fontFamily:body,color:main,opacity:id===0?1:enter(t,0,9),overflow:'hidden'}}>
 <BG paper={paper}/>
 {!pic&&id!==8&&<Ribbon t={id*33+t} paper={paper} amp={id===1?.16:1}/>}
 <div style={{...abs,inset:0,background:'linear-gradient(90deg,'+(paper?'#f5f9ff':'#070e1e')+' 8%,transparent 68%)'}}/>
 <Mark paper={paper}/>
 <div style={{...abs,right:105,top:91,...mono,color:paper?'#434f86':'#c4d9fc'}}>{number} &nbsp; / &nbsp; {chapter}</div>
 {id!==8&&<div style={{...abs,left:103,top:pic?222:id===6?238:283,...head,fontSize:pic?107:128}}>
 <div style={{opacity:a,transform:'translateY('+dy+'px)'}}>{title}</div>
 <div style={{opacity:b,transform:'translateY('+((1-b)*50)+'px)',color:accent}}>{second}</div>
 <div style={{fontFamily:body,marginTop:45,letterSpacing:-1,fontWeight:500,fontSize:39,opacity:c}}>{desc}</div>
 </div>}
 {[0,1,2,5,9].includes(id)&&<Orbit frame={id===0?u*111:id===1?111+u*104:id===2?214-u*183:id===5?u*93:52-u*39} x={750+90*(1-a)} y={108+12*Math.sin(u*6)} w={1160}/>}
 {id===1&&<Bars t={t*.2} x={105} y={664} w={515} col={accent}/>}
 {id===2&&<div style={{...abs,top:668,left:100,opacity:c,display:'flex',alignItems:'center',gap:22,fontSize:33}}><Img src={staticFile('icon.png')} width={96} height={96}/>DualSense &amp; DualSense Edge</div>}
 {id===3&&<>
 <Screen x={826} y={211+(1-a)*110} w={1006} tilt={-10+u*7} name="controls-en"/>
 {['Xbox 360','DualShock 4'].map((v,i)=>{const p=enter(t,29+i*55);return <div key={v} style={{...abs,left:108+i*313,top:712,background:i?ink:accent,color:snow,padding:'22px 38px',borderRadius:26,fontSize:34,fontWeight:600,opacity:p,transform:'translateX('+((1-p)*45)+'px)'}}>{v}</div>})}</>}
 {pic&&<>
 <Screen name={id===4?'studio-en':t<85?'haptics-en':'accuracy-en'} x={733-35*u} y={215+dy} w={1090+50*u} tilt={-7+u*6}/>
 {id===4?<>{['L     85 Hz','R     238 Hz'].map((s,i)=><React.Fragment key={i}>
 <div style={{...abs,top:504+i*155,left:112,...mono,fontSize:31,color:i?lav:blue}}>{s}</div>
 <Bars t={t*(1+i*.52)} x={112} y={542+i*155} w={491} col={i?lav:blue}/></React.Fragment>)}
 <div style={{...abs,top:861,left:112,background:'#243353',width:490,height:5}}><div style={{background:accent,height:'100%',width:u*100+'%'}}/></div>
 </>:['Adaptive triggers','Gyro aiming','DSU motion'].map((v,i)=><div key={v} style={{...abs,top:522+99*i,left:112,fontSize:39,opacity:enter(t,i*55+8)}}><span style={{color:accent}}>0{i+1}　</span>{v}</div>)}</>}
 {id===6&&<>
 <Orbit frame={32+u*160} x={996} y={151} w={835}/>
 <div style={{...abs,display:'flex',top:772,left:117,alignItems:'center'}}>
 {['Game','Virtual DualSense','Bluetooth','Controller'].map((s,i)=><React.Fragment key={s}>
 {i>0&&<div style={{position:'relative',width:164,height:3,background:'#7590c8'}}><div style={{...abs,top:-7,left:(t*4+50*i)%150,width:17,height:17,borderRadius:20,background:mint,boxShadow:'0 0 14px #37ffff'}}/></div>}
 <div style={{opacity:enter(t,i*17),padding:'25px 42px',border:'2px solid '+(i===1?mint:'#8995c0'),color:i===1?mint:snow,background:'#101930',fontSize:36,fontWeight:600,borderRadius:24}}>{s}</div></React.Fragment>)}</div>
 <div style={{...abs,top:640,left:113,fontSize:31,color:lav,opacity:enter(t,128)}}>Haptics　/　Triggers　/　Light bar</div>
 </>}
 {id===8&&<>
 <div style={{...abs,top:178,width:'100%',textAlign:'center',...head,fontSize:78,opacity:a}}>Four profiles. <span style={{color:accent}}>Two languages.</span></div>
 <Screen name="controls-en" x={65} y={336+dy} w={862}/><Screen name="controls-fa" x={980} y={336+(1-b)*85} w={862}/>
 </>}
 {id===9&&<div style={{...abs,left:108,top:728,opacity:c,fontSize:37,fontWeight:600,lineHeight:1.7}}>
 <div style={{color:blue}}>github.com/basiliemami1-art/dualsense-studio</div>Installer &amp; portable ZIP</div>}
 </AbsoluteFill>
};
