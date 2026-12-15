import { Directive, ElementRef, HostListener, OnInit, forwardRef } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

/** Interpreta una hora de 24 h escrita a mano («9», «930», «18:30»). Devuelve «HH:MM» o null. */
export function parseTime24(text: string): string | null {
  const clean = text.trim();
  const match = /^(\d{1,2})(?::(\d{1,2}))?$/.exec(clean) ?? /^(\d{1,2})(\d{2})$/.exec(clean);
  if (!match) return null;
  const hours = Number(match[1]);
  const minutes = Number(match[2] ?? 0);
  if (hours > 23 || minutes > 59) return null;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
}

/**
 * Hora en formato de 24 horas (HH:MM). Reemplaza a `type="time"`, que según el idioma del navegador
 * pide a. m. o p. m. y muestra «--» si falta. El modelo es «HH:MM», o '' si la hora no es válida.
 */
@Directive({
  selector: 'input[appTime24]',
  standalone: true,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => TimeInputDirective), multi: true }]
})
export class TimeInputDirective implements ControlValueAccessor, OnInit {
  private onChange: (value: string) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  constructor(private readonly el: ElementRef<HTMLInputElement>) {}

  ngOnInit(): void {
    const input = this.el.nativeElement;
    input.maxLength = 5;
    input.inputMode = 'numeric';
    input.autocomplete = 'off';
    if (!input.placeholder) input.placeholder = 'HH:MM';
  }

  writeValue(value: string | null): void {
    this.el.nativeElement.value = value ?? '';
  }

  registerOnChange(fn: (value: string) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(disabled: boolean): void { this.el.nativeElement.disabled = disabled; }

  @HostListener('keydown', ['$event'])
  onKeydown(event: KeyboardEvent): void {
    if (event.ctrlKey || event.metaKey || event.altKey || event.key.length > 1) return;
    if (!/[0-9:]/.test(event.key)) event.preventDefault();
  }

  /** Mientras se escribe, «1830» pasa a «18:30»; una hora a medias todavía no vale. */
  @HostListener('input')
  onInput(): void {
    const input = this.el.nativeElement;
    if (/^\d{4}$/.test(input.value)) input.value = `${input.value.slice(0, 2)}:${input.value.slice(2)}`;
    this.onChange(/^\d{2}:\d{2}$/.test(input.value) ? parseTime24(input.value) ?? '' : '');
  }

  /** Al salir del campo, «9» queda «09:00». */
  @HostListener('blur')
  onBlur(): void {
    const input = this.el.nativeElement;
    const time = parseTime24(input.value);
    if (time) input.value = time;
    this.onChange(time ?? '');
    this.onTouched();
  }
}
