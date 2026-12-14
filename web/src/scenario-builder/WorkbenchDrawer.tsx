import { useEffect, useRef, type ReactNode } from 'react';
import { Button } from '../shared/ui';

export type Resource = 'account' | 'catalog';
export const resourceNames = { account: '내 계정', catalog: '콘텐츠 도감' } as const;

// One mounted content tree serves both the resource screen and contextual entry.
export function WorkbenchDrawer({ screen, request, close, switchResource, account, catalog, notice }: {
    screen?: Resource; request?: Resource; notice?: string; close: () => void; switchResource: (resource: Resource) => void; account: ReactNode; catalog: ReactNode;
}) {
    const dialog = useRef<HTMLDialogElement>(null);
    const header = useRef<HTMLHeadingElement>(null);
    const active = request ?? screen;
    const modal = Boolean(request);
    useEffect(() => {
        const node = dialog.current;
        if (!node) return;
        if (modal) {
            if (node.open && !node.matches(':modal')) node.close();
            if (!node.open) node.showModal();
            header.current?.focus();
        } else {
            if (node.matches(':modal')) node.close();
            if (screen) node.setAttribute('open', '');
            else node.removeAttribute('open');
        }
    }, [modal, screen]);
    return <dialog ref={dialog} className={request ? 'workbench-drawer' : 'workbench-resource'} aria-labelledby="resource-title"
        onCancel={event => {
            // Chromium file inputs bubble their own cancel event into the dialog.
            // Only the dialog's cancel request (Escape) closes the chooser.
            if (event.target !== event.currentTarget) return;
            event.preventDefault(); close();
        }}>
        <header className="workbench-resource-heading">
            <h2 id="resource-title" tabIndex={-1} ref={header}>{active ? resourceNames[active] : '자료'}</h2>
            {request && <Button size="compact" variant="outline" onClick={close}>가져오기 닫기</Button>}
        </header>
        {request && <nav className="builder-tools" aria-label="캐릭터 선택 자료">
            {(['catalog','account'] as const).map(resource => <Button key={resource} size="compact" variant="outline"
                aria-pressed={active===resource} onClick={() => switchResource(resource)}>{resourceNames[resource]}</Button>)}
        </nav>}
        {notice && <p className="notice" role="status">{notice}</p>}
        <div hidden={active !== 'account'}>{account}</div>
        <div hidden={active !== 'catalog'}>{catalog}</div>
    </dialog>;
}
