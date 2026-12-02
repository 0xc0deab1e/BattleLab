import type { ComponentProps } from 'react';
import { Slot } from '@radix-ui/react-slot';
import { cva, type VariantProps } from 'class-variance-authority';
import { clsx, type ClassValue } from 'clsx';
import { twMerge } from 'tailwind-merge';

export const cn = (...input: ClassValue[]) => twMerge(clsx(input));
const buttonVariants = cva(
    'inline-flex shrink-0 items-center justify-center gap-2 rounded-md px-3 text-sm font-medium transition-colors focus-visible:outline-2 focus-visible:outline-ring disabled:pointer-events-none disabled:opacity-40 [&_svg]:size-4',
    { variants: { variant: {
        default: 'bg-primary text-primary-foreground hover:brightness-110',
        outline: 'border border-border bg-background hover:bg-muted',
        ghost: 'text-muted-foreground hover:bg-muted hover:text-foreground',
        destructive: 'border border-destructive/35 text-destructive hover:bg-destructive/10'
    }, size: { default: 'h-9', compact: 'h-8 px-2.5 text-xs', icon: 'size-8 p-0' } },
    defaultVariants: { variant: 'default', size: 'default' } }
);

export function Button({ className, asChild, variant, size, type = 'button', ...props }:
    ComponentProps<'button'> & VariantProps<typeof buttonVariants> & { asChild?: boolean }) {
    const Tag = asChild ? Slot : 'button';
    return <Tag type={type} data-slot="button" data-variant={variant} data-size={size} className={cn(buttonVariants({ variant, size }), className)} {...props} />;
}
const badgeVariants = cva('inline-flex items-center gap-1.5 rounded border px-2 py-0.5 text-[11px] font-medium whitespace-nowrap', {
    variants: { tone: {
        neutral: 'border-border bg-muted text-muted-foreground',
        success: 'border-primary/30 bg-primary/10 text-primary',
        warning: 'border-warning/30 bg-warning/10 text-warning',
        danger: 'border-destructive/30 bg-destructive/10 text-destructive'
    } }, defaultVariants: { tone: 'neutral' }
});
export function Badge({ tone, className, ...props }: ComponentProps<'span'> & VariantProps<typeof badgeVariants>) {
    return <span data-slot="badge" className={cn(badgeVariants({ tone }), className)} {...props} />;
}
