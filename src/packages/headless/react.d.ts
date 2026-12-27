import { type HTMLAttributes } from 'react';
import * as core from './headless.js';
type Part<P> = P extends core.Attributes ? HTMLAttributes<any> : P extends (...args: infer A) => core.Attributes ? (...args: A) => HTMLAttributes<any> : P;
type Parts<C> = {
    [K in keyof C as K extends 'sync' | 'adopt' ? never : K]: Part<C[K]>;
};
export interface OpenOptions {
    /** Whether it is open. Leave it out to let the component keep track itself. */
    isOpen?: boolean;
    defaultOpen?: boolean;
    onOpenChange?: (isOpen: boolean) => void;
}
export interface ValueOptions<T, V = T> {
    /** What is chosen. Leave it out to let the component keep track itself. */
    value?: V;
    defaultValue?: NoInfer<V>;
    onChange?: (value: T) => void;
}
/** Something that opens beside a button. */
export declare function usePopover(options?: OpenOptions): Parts<ReturnType<typeof core.popover>>;
/** A button with a list of things to do. */
export declare function useMenu(options?: OpenOptions): Parts<ReturnType<typeof core.menu>>;
/** A button that shows the chosen value and opens a list of others. */
export declare function useListbox<T extends string>(options?: OpenOptions & ValueOptions<T, T | null>): Parts<ReturnType<typeof core.listbox<T>>>;
/** A field that searches among the values to choose from. Show the options that fit with what is in `query`. */
export declare function useCombobox<T extends string>(options?: OpenOptions & ValueOptions<T | null> & {
    /** What the field shows for a value. */
    text?: (value: T) => string;
}): Parts<ReturnType<typeof core.combobox<T>>>;
/** A short text about something, such as a button with only an icon. */
export declare function useTooltip(options?: OpenOptions): Parts<ReturnType<typeof core.tooltip>>;
/** Something that the user must finish or close before going on. */
export declare function useDialog(options?: OpenOptions & Parameters<typeof core.dialog>[2]): Parts<ReturnType<typeof core.dialog>>;
/** A button that shows and hides what comes after it. */
export declare function useDisclosure(options?: OpenOptions): Parts<ReturnType<typeof core.disclosure>>;
/** Tabs, where one panel is shown at a time. */
export declare function useTabs<T extends string>(options: Parameters<typeof core.tabs>[2] & Omit<ValueOptions<T>, 'value' | 'defaultValue'> & ({
    value: T;
} | {
    defaultValue: NoInfer<T>;
})): Parts<ReturnType<typeof core.tabs<T>>>;
/** The columns that a table can be sorted by. Sort the list in `onChange`, or by what is in `column`. */
export declare function useSorting<T extends string>(options?: ValueOptions<core.Sort<T>, core.Sort<T> | null>): Parts<ReturnType<typeof core.sorting<T>>>;
/** A text that turns into a field when the user wants to change it. */
export declare function useEditable({ value, onSave }: {
    value: string;
    onSave: (value: string) => void;
}): Parts<ReturnType<typeof core.editable>>;
export {};
