'use strict';

const { Plugin, Notice, Component, MarkdownRenderer } = require("obsidian");
const LIMIT = 180000;
const lead = /^( {0,3}(?:> ?)*)(\|.*)$/;
const brEnd = /<br[ \t]*\/?>[ \t]*$/i;
const brStart = /^<br[ \t]*\/?>[ \t]*/i;
const lastBar = /^(?:&#x20;|&#32;|&nbsp;|\u00a0)?[ \t]*\|[ \t]*$/i;

// Count only real delimiters. A backslash escapes precisely the next character.
function pipes(s) {
    let n = 0;
    for (let i = 0; i < s.length; i++) {
        if (s[i] === "\\") i++;
        else if (s[i] === "|") n++;
    }
    return n;
}

function protect(line, state, atStart) {
    const text = line.replace(/^\uFEFF? {0,3}(?:> ?)*[ \t]*/, "");
    if (state.fence) {
        if (state.fence.test(text)) state.fence = null;
        return true;
    }
    if (atStart && /^---[ \t]*$/.test(text)) state.fence = /^(?:---|\.\.\.)[ \t]*$/;
    const fence = /^(\x60{3,}|~{3,})/.exec(text);
    if (fence) state.fence = new RegExp("^" + fence[1][0] + "{" + fence[1].length + ",}[ \\t]*$");
    if (text.startsWith("$$") && !text.slice(2).includes("$$")) state.fence = /\$\$/;
    if (text.startsWith("\\[") && !text.includes("\\]")) state.fence = /\\\]/;
    const html = /^<(pre|code|script|style|table|textarea)(?:[ >]|$)/i.exec(text);
    if (html && !text.toLowerCase().includes("</"+html[1].toLowerCase()+">"))
        state.fence = new RegExp("</"+html[1]+">", "i");
    if (text.startsWith("<!--") && !text.includes("-->")) state.fence = /-->/;
    if (text.trim() === "%%") state.fence = /^%%[ \t]*$/;
    return !!state.fence;
}

function complete(s, width) {
    return pipes(s) === width && /(?:^|[^\\])(?:\\\\)*\|[ \t]*$/.test(s);
}

// Merge only in a verified pipe table. Never consume a new row, prose after a
// blank line, or a delimiter that cannot be reconciled with the header.
function assemble(lines, begin, prefix, width) {
    let row = lines[begin].slice(prefix.length);
    let end = begin;
    const endLimit = Math.min(lines.length, begin + 48);
    for (;;) {
        if (complete(row, width)) return { row, end };
        const n = pipes(row);
        if (n >= width || row.length > 16384 || /(?:^|[^\\])\|[ \t]*$/.test(row) && n === 1) return null;
        let next = end + 2;
        while (next < endLimit && (!lines[next].trim() || lines[next].trim() === prefix.trim())) next += 2;
        if (next >= endLimit || !lines[next].startsWith(prefix)) return null;
        const part = lines[next].slice(prefix.length).trimStart();
        if (lastBar.test(part) && n === width - 1) {
            return {row:row.trimEnd() + " |", end:next};
        }
        if (!part || /^(?:\||#{1,6}\s|>|~{3}|\x60{3}|\$\$|---|\\\[|%%|<!--|<(?:pre|code|table)\b)/i.test(part)) return null;
        const left = brEnd.test(row);
        const right = brStart.test(part);
        if (left || right) {
            // Treat paired break markers on either side of the pasted gap as one.
            if (!right && !pipes(part) && !brEnd.test(part)) return null;
            if (/[\x60$]/.test(row) && !closedInline(row)) return null;
            row = row.replace(brEnd,"").trimEnd() + "<br>" + part.replace(brStart,"");
        } else if (next === end+2 && n < width && pipes(part)>0 &&
                   complete(row + part, width) && closedInline(row)) {
            row = row.trimEnd() + "<br>" + part;
        } else return null;
        end = next;
    }
}

function closedInline(row) {
    const marks = row.replace(/\\./g,"").match(/\x60+|\$+/g) || [];
    let active = "";
    for (const mark of marks) {
        if (!active) active = mark;
        else if (active === mark) active = "";
    }
    return !active;
}

function repair(text) {
    if (typeof text !== "string" || text.length > LIMIT || !text.includes("|"))
        return {text, fixed:0, tables:0};
    const lines = text.split(/(\r\n|\r|\n)/);
    const state = {};
    const output = [];
    let fixed = 0, tables = 0, width = 0, prefix = "";
    for (let i=0; i<lines.length; i+=2) {
        const line = lines[i];
        if (protect(line,state,i===0)) width=0;
        else {
            const header = lead.exec(line);
            if (header && i+2<lines.length && lines[i+2].startsWith(header[1]+"|")) {
                const divider = lines[i+2].slice(header[1].length).trimEnd();
                if (divider.endsWith("|") && divider.includes("-")) {
                    const cols = divider.slice(1,-1).split("|");
                    if (cols.length >= 2 && cols.every(c=>/^[ \t]*:?-{2,}:?[ \t]*$/.test(c)) &&
                        complete(header[2],cols.length+1)) {
                        width = cols.length + 1;
                        prefix = header[1];
                        tables++;
                        output.push(line,lines[i+1],lines[i+2],lines[i+3]||"");
                        i+=2;
                        continue;
                    }
                }
            }
            if (width && line.startsWith(prefix+"|")) {
                const result = assemble(lines,i,prefix,width);
                if (result) {
                    if (result.end !== i) fixed++;
                    output.push(prefix+result.row,lines[result.end+1]||"");
                    i=result.end;
                    continue;
                }
            }
            width=0;
        }
        output.push(line,lines[i+1]||"");
    }
    return {text:fixed ? output.join("") : text, fixed, tables};
}

function protectedTarget(editor) {
    if (editor.listSelections().length !== 1) return true;
    const from = editor.getCursor("from");
    const current = editor.getLine(from.line);
    if (/^(?:\t| {4})/.test(current) || (lead.test(current) && !editor.somethingSelected())) return true;
    if (from.line>16000) return true;
    const state={};
    for(let n=0;n<from.line;n++) protect(editor.getLine(n),state,n===0);
    if (state.fence) return true;
    return !closedInline(current.slice(0,from.ch));
}

// Use Easy Typing's existing plain-paste path for this single transaction.
// No saved settings or global formatting rules are changed.
function insert(app, editor, text) {
    const et=app.plugins?.getPlugin?.("easy-typing-obsidian");
    if (et?.pasteDetected && typeof et.markPaste==="function") {
        try { et.markPaste(true); } catch { /* Optional compatibility only. */ }
    }
    editor.replaceSelection(text);
}

class SuishouPaste extends Plugin {
    // In-app regression check. Only a synthetic clipboard event and an unmounted
    // element are used; this never opens a note or accesses the system clipboard.
    async checkRendering() {
        const sample=["| 编号 | 类型 | 内容 |","| --- | --- | --- |",
            "| DOC-A<br>","","<br>日期 | 报告 | 一<br>","","<br>二<br>","","<br>三 |",
            ...[1,2,3].flatMap(n=>["| DOC-A"+n+"<br>","","<br>日期 | 附件 | 说明。",""," |"])].join("\n");
        const data=new DataTransfer();
        data.setData("text/plain",sample);
        const event=new ClipboardEvent("paste",{clipboardData:data,cancelable:true});
        let hits=0, markdown="";
        const editor={getCursor:()=>({line:0,ch:0}),getLine:()=>"",listSelections:()=>[{}],
            somethingSelected:()=>false,replaceSelection:value=>{hits++;markdown=value;}};
        this.onPaste(event,editor);
        const fragment=document.createElement("div"), component=new Component();
        component.load();
        try {
            await MarkdownRenderer.render(this.app,markdown,fragment,"",component);
            return {hits,prevented:event.defaultPrevented,lines:markdown.split("\n").length,
                rows:fragment.querySelectorAll("tbody tr").length,cells:fragment.querySelectorAll("td").length,
                breaks:fragment.querySelectorAll("td br").length,complete:fragment.textContent.includes("DOC-A3")};
        } finally {component.unload();}
    }
    onPaste(event, editor) {
        const data=event.clipboardData;
        if (event.defaultPrevented || !data || data.files?.length ||
            Array.from(data.types || []).some(t=>t==="Files" || t.startsWith("image/"))) return;
        const input=data.getData("text/plain");
        const result=repair(input);
        if (!result.tables || protectedTarget(editor)) return;
        // Leave good tables alone unless a second conversion could alter the source.
        if (!result.fixed && !/<br[ \t]*\/?>|[A-Za-z]\d|\d[A-Za-z]/i.test(input)) return;
        event.preventDefault();
        insert(this.app,editor,result.text);
    }
    onload() {
        this.registerEvent(this.app.workspace.on("editor-paste",this.onPaste.bind(this)));
        this.addCommand({
            id:"repair-selected-table",name:"修复选中的 Markdown 表格",
            editorCallback:editor=>{
                if (!editor.somethingSelected()) return new Notice("请先选中表头和需要修复的表格。");
                if (protectedTarget(editor)) return new Notice("已跳过代码、公式或多光标选择。");
                const result=repair(editor.getSelection());
                if(!result.fixed) return new Notice("没有找到可安全合并的表格行。");
                insert(this.app,editor,result.text);
                new Notice("已修复 "+result.fixed+" 行，Ctrl + Z 可撤销。");
            }
        });
        this.addCommand({
            id:"copy-as-obsidian-markdown",name:"复制为 Obsidian Markdown",
            editorCallback:async editor=>{
                if(!editor.somethingSelected()) return new Notice("请先选中要复制的文字。");
                const text=editor.getSelection();
                try {
                    await navigator.clipboard.writeText(protectedTarget(editor)?text:repair(text).text);
                    new Notice("已复制 Markdown 原文。");
                } catch { new Notice("无法写入剪贴板，请稍后重试。"); }
            }
        });
    }
}
module.exports=SuishouPaste;
module.exports.repair=repair;
module.exports.protectedTarget=protectedTarget;
