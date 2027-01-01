'use strict';
const $=id=>document.getElementById(id);
const labels={oak:'بلوط زرین',tree:'درخت بلند',log:'کندهٔ کوتاه'};
function buildField(obstacles,units,{columns=8,rows=8}={}){
  if(!$('knight'))document.body.insertAdjacentHTML('afterbegin',`<svg xmlns="http://www.w3.org/2000/svg" width="0" height="0" aria-hidden="true" style="position:absolute">
  <defs>
    <symbol id="knight" viewBox="0 0 48 48"><path d="M24 4 41 10V22Q40 35 24 44Q8 35 7 22V10Z" fill="none" stroke="currentColor" stroke-width="3"/><path d="M24 10V37Q35 30 35 22V14Z" fill="currentColor"/></symbol>
    <symbol id="archer" viewBox="0 0 48 48"><path d="M8 9Q38 9 39 40L8 9ZM6 42 39 9M28 10 39 9 38 20" fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="3"/></symbol>
    <symbol id="mage" viewBox="0 0 48 48"><path d="M27 3 8 28H22L17 46 41 17H27L35 3Z" fill="currentColor"/></symbol>
    <symbol id="raider" viewBox="0 0 48 48"><path d="M13 30 33 6 42 5 41 14 18 35Z" fill="currentColor"/><path d="M7 25 23 41M6 42 15 33" stroke="currentColor" stroke-linecap="round" stroke-width="4"/></symbol>
    <symbol id="tree" viewBox="0 0 48 48"><path d="M21 45V33H27V45Z" fill="#b28b56"/><path d="M24 2 12 20H17L7 32H13L4 39H44L35 32H41L30 20H36Z" fill="#198466" stroke="#92bb7a" stroke-width="2"/><path d="M24 6 16 19H24V30H13L24 15Z" fill="#a2c576"/></symbol>
    <symbol id="oak" viewBox="0 0 48 48"><path d="M19 46 22 32 12 22 24 28 37 17 27 33 30 46Z" fill="#db9956"/><path d="M9 34Q-3 29 6 17 4 8 17 8 23 -4 33 7 45 7 43 20 51 35 32 35L25 31 16 35Z" fill="#ce872b" stroke="#ffce71" stroke-width="2"/><path d="M8 23Q8 11 19 12 24 2 31 10L37 15 26 15 20 23 15 19Z" fill="#ffe38b"/></symbol>
    <symbol id="log" viewBox="0 0 48 48"><path d="M11 13 9 29 3 38 17 37 23 42 32 36 45 38 38 27 37 13Z" fill="#8f5637" stroke="#cf995b" stroke-width="2"/><ellipse cx="24" cy="14" rx="14" ry="8" fill="#f3c785"/><ellipse cx="24" cy="14" rx="8" ry="4" fill="none" stroke="#a1643d" stroke-width="2"/><path d="M15 22 14 31M26 26V36M33 21 34 29" stroke="#ddb06e" stroke-width="2"/></symbol>
    <symbol id="arrow" viewBox="0 0 48 48"><path d="M24 42V8M11 21 24 8 37 21" fill="none" stroke="currentColor" stroke-width="4" stroke-linecap="round" stroke-linejoin="round"/></symbol>
  </defs>
</svg>
`);
  const cells=new Map();
  const file=i=>String.fromCharCode(65+i);
  $('field').style.setProperty('--columns',columns);
  $('field').style.setProperty('--rows',rows);
  const axis=t=>{const el=document.createElement('span');el.className='axis';el.textContent=t;$('field').append(el)};
  axis('');
  for(let x=0;x<columns;x++)axis(file(x));
  for(let y=1;y<=rows;y++){
    axis(y);
    for(let x=0;x<columns;x++){
      const id=file(x)+y,b=document.createElement('button');
      b.dataset.cell=id;
      b.onclick=()=>{$('detail').textContent=b.getAttribute('aria-label')};
      $('field').append(b);
      cells.set(id,{b,x,y});
    }
  }
  // Four-way walking. Allies may be crossed, but no occupied tile is a destination.
  function walk(start,limit){
    const cost=new Map([[start,0]]);
    for(const [id,n] of cost){
      if(n>=limit)continue;
      const {x,y}=cells.get(id);
      for(const [dx,dy] of [[1,0],[-1,0],[0,1],[0,-1]]){
        const target=file(x+dx)+(y+dy);
        if(cells.has(target)&&!cost.has(target)&&!obstacles[target]&&!units[target]?.[2])cost.set(target,n+1);
      }
    }
    return cost;
  }
  const icon=name=>'<svg aria-hidden="true" viewBox="0 0 48 48"><use href="#'+name+'"/></svg>';
  return {cells,walk,icon};
}
