import { createRoot } from 'react-dom/client';
import { Simulator } from './simulator/Simulator';
import './style.css';

createRoot(document.getElementById('root')!).render(<Simulator />);
