import { useEffect, useState } from 'react';
import { Button } from './ui';

const eventName = 'battlelab-operation-failed';
export function notifyFailure(message: string) {
    window.dispatchEvent(new CustomEvent(eventName, { detail: message }));
}

export function FailureToasts() {
    const [messages, setMessages] = useState<{ message: string; id: number }[]>([]);
    useEffect(() => {
        let id = 0;
        const pending = new Map<string, number>();
        const receive = (event: Event) => {
            const message = (event as CustomEvent<string>).detail;
            if (pending.has(message)) return;
            const key = ++id;
            setMessages(old => [...old.slice(-2), { message, id: key }]);
            pending.set(message, window.setTimeout(() => {
                pending.delete(message);
                setMessages(old => old.filter(item => item.id !== key));
            }, 6500));
        };
        window.addEventListener(eventName, receive);
        return () => {
            window.removeEventListener(eventName, receive);
            pending.forEach(timer => window.clearTimeout(timer));
        };
    }, []);
    return <div className="failure-toasts" aria-live="assertive">{messages.map(item =>
        <div key={item.id} data-testid="failure-toast" className="alert">
            <span>{item.message}</span>
            <Button size="compact" variant="ghost" aria-label="알림 닫기"
                onClick={() => setMessages(old => old.filter(row => row.id !== item.id))}>닫기</Button>
        </div>)}</div>;
}
