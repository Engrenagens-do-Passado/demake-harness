'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict');
const {entriesByNumber}=require('./catalogo.cjs');
test('published references keep their IDs when a title leaves the catalogue',()=>{
 const book={jogos:[{original:'a'},{original:'b'},{original:'c'}]};
 assert.equal(entriesByNumber(book).get(3).original,'c');
 const sparse=entriesByNumber({jogos:[{original:'a',numero:1},{original:'c',numero:3}]});
 assert.equal(sparse.get(2),undefined);assert.equal(sparse.get(3).original,'c');
 for(const numero of [2,0,null,-1,1.5,'1']){
  assert.throws(()=>entriesByNumber({jogos:[{numero},{numero:2}]}));
 }
});
