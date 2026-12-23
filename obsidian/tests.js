"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const path = require("node:path");
const bundle = path.join(__dirname,"suishou-markdown-paste","main.js");
const mod={exports:{}};
class Plugin {
    registerEvent() {}
    addCommand(c) { this.commands[c.id]=c; }
}
const ctx={module:mod,require:id=>{assert.equal(id,"obsidian");return {Plugin,Notice:class{}}}};
vm.runInNewContext(fs.readFileSync(bundle,"utf8"),ctx);
const Suishou=mod.exports;
const {repair}=Suishou;
const h="| 编号 | 内容 | 进度 |\n| --- | :---: | ---: |\n";
const body="| **DOC-A**<br>\n\n<br>时间 | 一<br>\n\n<br>二 | 三。 |\n| B1<br>\n\n<br>时间 | 文件 | 说明。\n\n |";
const expected="| **DOC-A**<br>时间 | 一<br>二 | 三。 |\n| B1<br>时间 | 文件 | 说明。 |";
const broken=h+body, fixed=h+expected;
let count=0;
function pair(before,after) {
    assert.equal(repair(before).text,after);
    assert.equal(repair(after).text,after);
    count++;
}
pair(broken,fixed);
pair(broken.replaceAll("\n","\r\n"),fixed.replaceAll("\n","\r\n"));
pair("前面\n\n"+broken+"\n\n## 后面\n\n"+broken,"前面\n\n"+fixed+"\n\n## 后面\n\n"+fixed);
pair(h+"| 1 | 2 | 3\n\n&#x20;|",h+"| 1 | 2 | 3 |");
pair(h+"| 1 | 2 | 3\n\n&nbsp; |",h+"| 1 | 2 | 3 |");
pair(h+"| a | b\nc | d |",h+"| a | b<br>c | d |");
pair(h+"| a<br />\n下一行 | b | c |",h+"| a<br>下一行 | b | c |");
pair(h+"| a\\|b | [[链接\\|标题]] | $a+b$。\n\n |",h+"| a\\|b | [[链接\\|标题]] | $a+b$。 |");
pair(h+"| a | 2 | 3\n\n说明文字\n\n|",h+"| a | 2 | 3\n\n说明文字\n\n|");
const quote=s=>s.split("\n").map(x=>"> "+x).join("\n");
pair(quote(broken),quote(fixed));
const fences=[["~~~txt","~~~"],["\x60\x60\x60md","\x60\x60\x60"],["$$","$$"],["\\[","\\]"],["<pre>","</pre>"],["<!--","-->"],["---","---"],["%%","%%"]];
for(const [a,b] of fences){
    const part=a+"\n"+broken+"\n"+b;
    pair(part+"\n\n"+broken,part+"\n\n"+fixed);
}
for(const s of [
    body, "普通文本<br>\n\n<br>下一段",fixed,h+"| x | y | z |",h+"| x | y | <br><br> z |\n",
    h+"| x | y | z\n\n| a | b | c |",h+"| a <br>\n\n# 正文\n\n| b | c |",
    h+"| a | b | $x<br>\n\n<br>y$ |",h+"| a | b | \x60x<br>\n\n<br>y\x60 |",
    h+"| a | b | c\\|\n\n正文",h+"| a | b | c\n\n---\n\n正文",broken+"a".repeat(180001)
]) pair(s,s);
let handler,plain,selection,changes;
const test=new Suishou();
test.app={workspace:{on(name,fn){assert.equal(name,"editor-paste"); handler=fn;}},
    plugins:{getPlugin(){return {pasteDetected:true,markPaste:x=>{plain=x;}};}}};
test.commands={};
test.onload();
function simulate(input,opts={}) {
    let prevented=false;
    selection=input;
    changes=0;plain=false;
    const ed={getLine:()=>opts.open||"",getCursor:()=>({line:opts.open?1:0,ch:0}),listSelections:()=>opts.multi?[{},{}]:[{}],
        somethingSelected:()=>!!opts.select,getSelection:()=>selection,replaceSelection:t=>{changes++;selection=t;}};
    if (opts.select) test.commands["repair-selected-table"].editorCallback(ed);
    else handler({clipboardData:{getData:()=>input,files:opts.file?[{}]:[],types:opts.image?["image/png"]:["text/plain"]},
        preventDefault(){prevented=true;},defaultPrevented:!!opts.prevented},ed);
    if(opts.skip){assert.equal(changes,0);assert.equal(prevented,false);}
    else {assert.equal(changes,1);assert.equal(selection,opts.want||fixed);assert.ok(plain);if(!opts.select) assert.ok(prevented);}
    count++;
}
simulate(broken);
simulate(broken,{select:true});
simulate(fixed);
simulate("正文",{skip:true});
for(const opts of [{open:"~~~"},{open:"$$"},{file:true},{image:true},{multi:true},{prevented:true}])
    simulate(broken,{...opts,skip:true});
if(process.env.TABLE_SAMPLE) {
    const original=Buffer.from(process.env.TABLE_SAMPLE,"base64").toString("utf8");
    const result=repair(original);
    const rows=result.text.split(/\r?\n/).filter(l=>l.startsWith("|"));
    assert.equal(result.fixed,4);
    assert.equal(result.tables,1);
    assert.equal(rows.length,6);
    assert.ok(rows.every(l=>l.split("|").length===5));
    assert.equal((result.text.match(/<br>/g)||[]).length,6);
    const strip=s=>s.replace(/<br>|\s/g,"");
    assert.equal(strip(original),strip(result.text));
    pair(original,result.text);
    simulate(original,{want:result.text});
    console.log("Matched sample: 4 data rows, 3 columns, 6 cell breaks. Text preserved.");
}
console.log("Passed "+count+" repair, selection and paste cases.");
