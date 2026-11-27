const screen=document.querySelector('#compare-screen'),width=document.querySelector('#compare-width');
function render(){
  const value=width.value==='mobile'?390:screen.value==='login'?1440:1280;
  for(const side of ['before','after']){
    const src=(side==='before'?'before/':'evidence/')+screen.value+'-'+value+'.png';
    document.querySelector('#'+side+'-image').src=src;document.querySelector('#'+side+'-link').href=src;
  }
}
screen.addEventListener('change',render);width.addEventListener('change',render);render();
