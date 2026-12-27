'use strict';
// Catalog numbers also appear in reference receipts, chapter tables and links.
// Early collections used one-based array offsets and have no explicit IDs.
function entriesByNumber(catalogue){
 const result=new Map();
 catalogue.jogos.forEach((entry,i)=>{
  const number=Object.hasOwn(entry,'numero')?entry.numero:i+1;
  if(!Number.isSafeInteger(number)||number<1||result.has(number))throw Error('Invalid catalogue number '+number);
  result.set(number,entry);
 });
 return result;
}
module.exports={entriesByNumber};
