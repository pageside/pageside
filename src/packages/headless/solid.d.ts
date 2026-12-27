import { type Accessor, type JSX } from 'solid-js';
import * as core from './headless.js';
type Attributes = Omit<JSX.HTMLAttributes<any>, 'tabindex' | 'tabIndex'>;
type Part<P> = P extends core.Attributes ? Attributes : P extends (...args: infer A) => core.Attributes ? (...args: A) => Attributes : P;
type Parts<C> = {
    [K in keyof C as K extends 'sync' | 'adopt' ? never : K]: Part<C[K]>;
};
export interface OpenOptions {
    /** Whether it is open. Leave it out to let the component keep track itself. */
    isOpen?: Accessor<boolean>;
    defaultOpen?: boolean;
    onOpenChange?: (isOpen: boolean) => void;
}
export interface ValueOptions<T, V = T> {
    /** What is chosen. Leave it out to let the component keep track itself. */
    value?: Accessor<V>;
    defaultValue?: NoInfer<V>;
    onChange?: (value: T) => void;
}
/** Something that opens beside a button. */
export declare const createPopover: (options?: OpenOptions) => Parts<{
    open: () => void;
    close: () => void;
    isOpen: boolean;
    button: core.Attributes;
    panel: core.Attributes;
    sync(): void;
    adopt: () => void;
}>;
/** A button with a list of things to do. */
export declare const createMenu: (options?: OpenOptions) => Parts<{
    open: () => void;
    close: () => void;
    isOpen: boolean;
    button: core.Attributes;
    list: core.Attributes;
    item: (isDisabled?: boolean) => core.Attributes;
    sync: () => void;
    adopt: () => void;
}>;
/** A button that shows the chosen value and opens a list of others. */
export declare const createListbox: <T extends string>(options?: OpenOptions & ValueOptions<T, T | null>) => Parts<{
    open: () => void;
    close: () => void;
    isOpen: boolean;
    label: core.Attributes;
    button: core.Attributes;
    list: core.Attributes;
    option: (own: T, isDisabled?: boolean) => core.Attributes;
    sync: () => void;
    adopt: () => void;
}>;
/** A field that searches among the values to choose from. Show the options that fit with what is in `query`. */
export declare const createCombobox: <T extends string>(options?: OpenOptions & ValueOptions<T | null> & {
    /** What the field shows for a value. */
    text?: (value: T) => string;
}) => Parts<{
    open: () => void;
    close: () => void;
    readonly isOpen: boolean;
    readonly query: string;
    readonly label: core.Attributes;
    readonly input: core.Attributes;
    readonly button: core.Attributes;
    readonly list: core.Attributes;
    option: (own: T, isDisabled?: boolean) => core.Attributes;
    sync(): (() => void) | undefined;
}>;
/** A short text about something, such as a button with only an icon. */
export declare const createTooltip: (options?: OpenOptions) => Parts<{
    readonly isOpen: boolean;
    readonly trigger: core.Attributes;
    readonly tip: core.Attributes;
    sync(): (() => void) | undefined;
}>;
/** Something that the user must finish or close before going on. */
export declare const createDialog: (options?: OpenOptions & Parameters<typeof core.dialog>[2]) => Parts<{
    open: () => void;
    close: () => void;
    isOpen: boolean;
    openButton: core.Attributes;
    element: core.Attributes;
    title: core.Attributes;
    description: core.Attributes;
    closeButton: core.Attributes;
    sync(): void;
}>;
/** A button that shows and hides what comes after it. */
export declare const createDisclosure: (options?: OpenOptions) => Parts<{
    open: () => void;
    close: () => void;
    isOpen: boolean;
    button: core.Attributes;
    panel: core.Attributes;
}>;
/** Tabs, where one panel is shown at a time. */
export declare const createTabs: <T extends string>(options: Parameters<typeof core.tabs>[2] & Omit<ValueOptions<T>, 'value' | 'defaultValue'> & ({
    value: Accessor<T>;
} | {
    defaultValue: NoInfer<T>;
})) => Parts<{
    readonly list: core.Attributes;
    tab: (own: T, isDisabled?: boolean) => core.Attributes;
    panel: (own: T) => core.Attributes;
}>;
/** The columns that a table can be sorted by. Sort the list in `onChange`, or by what is in `column`. */
export declare const createSorting: <T extends string>(options?: ValueOptions<core.Sort<T>, core.Sort<T> | null>) => Parts<{
    readonly column: T | null;
    readonly isDescending: boolean;
    header: (column: T) => core.Attributes;
    button: (column: T) => core.Attributes;
}>;
/** A text that turns into a field when the user wants to change it. */
export declare const createEditable: ({ value, onSave }: {
    value: Accessor<string>;
    onSave: (value: string) => void;
}) => Parts<{
    edit: () => void;
    readonly isEditing: boolean;
    readonly button: core.Attributes;
    readonly input: core.Attributes;
    sync(): void;
}>;
export {};
