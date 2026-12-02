import { useEffect, useRef } from 'react';
import { basicSetup } from 'codemirror';
import { EditorState, Transaction } from '@codemirror/state';
import { EditorView } from '@codemirror/view';
import { tags } from '@lezer/highlight';
import { HighlightStyle, StreamLanguage, syntaxHighlighting } from '@codemirror/language';
import { setDiagnostics } from '@codemirror/lint';
import type { RuntimeError } from '../contracts/protocol';

const keywords = new Set(['scenario','unit','status','fighter','act','skill','effect','passive','trigger','targets',
    'each','when','sequence','attempt','cooldown','seed','max_turns','defense','attack','hp','speed','max_hp','gauge','levels']);
const dsl = StreamLanguage.define({
    startState: () => ({ depth: 0 }),
    token(stream, state) {
        if (stream.eatSpace()) return null;
        if (stream.eat(';')) { stream.skipToEnd(); return 'comment'; }
        if (stream.eat('(')) { state.depth++; return 'punctuation'; }
        if (stream.eat(')')) { state.depth = Math.max(0, state.depth - 1); return 'punctuation'; }
        if (stream.match(/^-?\d+(?:\.\d+)?%?(?=$|[\s)])/)) return 'number';
        if (stream.match(/^[^\s();]+/)) return keywords.has(stream.current()) ? 'keyword' : 'variableName';
        stream.next();
        return null;
    },
    indent(state, text, context) {
        return Math.max(0, state.depth - (text.startsWith(')') ? 1 : 0)) * context.unit;
    },
    languageData: { commentTokens: { line: ';' }, closeBrackets: { brackets: ['('] } }
});
const syntax = syntaxHighlighting(HighlightStyle.define([
    { tag: tags.keyword, color: 'var(--primary)', fontWeight: '600' },
    { tag: tags.number, color: 'var(--warning)' },
    { tag: tags.comment, color: 'var(--muted-foreground)', fontStyle: 'italic' },
    { tag: tags.punctuation, color: 'var(--gauge)' }
]));
const colors = EditorView.baseTheme({
    '&': { height: '100%', backgroundColor: 'var(--editor)' },
    '.cm-content': { padding: '12px 0 24px', caretColor: 'var(--primary)', fontFamily: 'var(--font-mono)' },
    '.cm-scroller': { fontSize: '12px', lineHeight: '1.7' },
    '.cm-gutters': { backgroundColor: 'var(--editor)', color: 'var(--muted-foreground)', borderRight: '1px solid var(--border)' },
    '.cm-gutterElement': { paddingRight: '8px' },
    '.cm-line': { padding: '0 10px' },
    '.cm-activeLine, .cm-activeLineGutter': { backgroundColor: 'var(--muted)' },
    '&.cm-focused': { outline: 'none' },
    '&.cm-focused .cm-selectionBackground, .cm-selectionBackground, .cm-content ::selection': { background: 'var(--selection) !important' }
});

type Diagnostic = RuntimeError & { location: NonNullable<RuntimeError['location']> };
export function DslEditor({ source, onEdit, diagnostic, jump, navigation }: {
    source: string; onEdit: (source: string) => void; diagnostic?: Diagnostic; jump: number; navigation?: Diagnostic['location'];
}) {
    const root = useRef<HTMLDivElement>(null);
    const editor = useRef<EditorView | null>(null);
    const edit = useRef(onEdit);
    edit.current = onEdit;
    const initial = useRef(source);
    useEffect(() => {
        const view = new EditorView({
            parent: root.current!,
            state: EditorState.create({ doc: initial.current, extensions: [
                basicSetup, dsl, syntax, colors, EditorState.tabSize.of(2),
                EditorView.contentAttributes.of({ 'aria-label': 'DSL 원문', spellcheck: 'false' }),
                EditorView.updateListener.of(update => {
                    if (update.docChanged && !update.transactions.some(t => t.annotation(Transaction.userEvent) === 'sync')) {
                        edit.current(update.state.doc.toString());
                    }
                })
            ] })
        });
        editor.current = view;
        return () => { editor.current = null; view.destroy(); };
    }, []);
    useEffect(() => {
        const view = editor.current;
        if (view && view.state.doc.toString() !== source) view.dispatch({
            changes: { from: 0, to: view.state.doc.length, insert: source },
            annotations: Transaction.userEvent.of('sync')
        });
    }, [source]);
    useEffect(() => {
        const view = editor.current;
        if (!view) return;
        const location = navigation ?? diagnostic?.location;
        if (!location) { view.dispatch(setDiagnostics(view.state, [])); return; }
        const line = view.state.doc.line(Math.max(1, Math.min(view.state.doc.lines, Number(location.line))));
        const from = Math.min(line.to, line.from + Math.max(0, Number(location.column) - 1));
        view.dispatch(setDiagnostics(view.state, diagnostic && !navigation ?
            [{ from, to: Math.min(line.to, from + 1), severity: 'error', message: diagnostic.message }] : []));
        if (jump) {
            view.dispatch({ selection: { anchor: from }, effects: EditorView.scrollIntoView(from, { y: 'center' }) });
            view.focus();
        }
    }, [diagnostic, jump, navigation]);
    return <div ref={root} className="dsl-editor" />;
}
