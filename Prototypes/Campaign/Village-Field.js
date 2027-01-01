'use strict';
function buildVillage(terrain,units,{columns=10,rows=10,blocksSight}={}){
  if(!$('seal'))document.body.insertAdjacentHTML('afterbegin',`<svg xmlns="http://www.w3.org/2000/svg" width="0" height="0" aria-hidden="true" style="position:absolute">
  <defs>
    <symbol id="seal" viewBox="0 0 48 48"><path d="M14 30 9 44 18 40 22 46 25 31M26 30 31 45 34 39 42 41 35 26" fill="currentColor"/><circle cx="24" cy="19" r="15" fill="#96262c" stroke="currentColor" stroke-width="3"/><path d="M24 8 31 19 24 30 17 19Z" fill="currentColor"/></symbol>
    <symbol id="wall" viewBox="0 0 48 48"><g fill="#ad9e89" stroke="#483e37" stroke-width="2"><path d="M3 9H23V22H3ZM24 9H45V22H24ZM3 23H14V36H3ZM15 23H34V36H15ZM35 23H45V36H35Z"/></g><path d="M4 10H22M26 10H44M16 24H33" stroke="#e8d9be" stroke-width="3"/></symbol>
    <symbol id="crate" viewBox="0 0 48 48"><path fill="#91522b" stroke="#ffc77e" stroke-width="3" d="M6 7H42V42H6Z"/><path d="M10 11 38 38M38 11 10 38" stroke="#e6ab61" stroke-width="5"/></symbol>
    <symbol id="house" viewBox="0 0 48 48"><path d="M7 22 24 8 41 22V42H7Z" fill="#ebc68e" stroke="#513024" stroke-width="3"/><path d="M31 7H37V22H31Z" fill="#b68e64"/><path d="M2 23 24 3 46 23 41 27 24 13 7 27Z" fill="#bd492e" stroke="#f59b61" stroke-width="2"/><path d="M18 42V31Q24 23 30 31V42Z" fill="#613623"/></symbol>
  </defs>
</svg>
`);
  const {cells,walk,icon}=buildField(terrain,units,{columns,rows});
  const terrainName={house:'خانه',wall:'دیوار سنگی',crate:'صندوق کوتاه',oak:'بلوط',tree:'درخت'};
  const opaque=blocksSight || (id=>!!terrain[id]&&terrain[id]!=='crate');
  const at=(x,y)=>String.fromCharCode(65+x)+y;
  const fa=n=>n.toLocaleString('fa-IR');
  $('field').insertAdjacentHTML('beforeend','<svg id="lines" viewBox="0 0 '+(columns+.48)+' '+(rows+.48)+'" aria-hidden="true"></svg>');

  // Compare the next row/column crossings without rounding corner intersections.
  function obstruction(from,to){
    const a=cells.get(from),b=cells.get(to);
    const dx=Math.abs(b.x-a.x),dy=Math.abs(b.y-a.y);
    const sx=Math.sign(b.x-a.x),sy=Math.sign(b.y-a.y);
    let x=a.x,y=a.y,i=0,j=0;
    while(i<dx||j<dy){
      const tx=(1+2*i)*dy,ty=(1+2*j)*dx;
      if(tx===ty && opaque(at(x+sx,y)) && opaque(at(x,y+sy)))return (i+.5)/dx;
      if(tx<=ty){x+=sx;i++}
      if(ty<=tx){y+=sy;j++}
      if(opaque(at(x,y)))return tx<=ty?(i-.5)/dx:(j-.5)/dy;
    }
    return null;
  }
  function ray(from,to,range,color){
    const a=cells.get(from),b=cells.get(to);
    const dx=b.x-a.x,dy=b.y-a.y,d=Math.hypot(dx,dy);
    const stop=obstruction(from,to);
    if(d>range)return false;
    const pt=t=>[a.x+.98+t*dx,a.y-.02+t*dy].join(' ');
    let line='<path d="M'+pt(.43/d)+'L'+pt(stop??1-.43/d)+'" stroke="'+color+'"/>';
    if(stop!==null)line+='<path class="cross" transform="translate('+pt(stop)+')" stroke="'+color+'" d="M-.12 -.12L.12 .12M-.12 .12L.12 -.12"/>';
    $('lines').insertAdjacentHTML('beforeend',line);
    return stop===null;
  }
  return {cells,walk,icon,terrainName,opaque,fa,ray,obstruction};
}
