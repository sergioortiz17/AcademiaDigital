import { Directive, ElementRef, HostListener, OnInit } from '@angular/core';

/**
 * Se aplica sola a todos los campos con calendario de Material: limita la escritura a
 * DD/MM/AAAA (10 caracteres, solo números y "/") y muestra el formato como guía.
 */
@Directive({ selector: 'input[matDatepicker]', standalone: true })
export class DateInputDirective implements OnInit {
  constructor(private readonly el: ElementRef<HTMLInputElement>) {}

  ngOnInit(): void {
    const input = this.el.nativeElement;
    input.maxLength = 10;
    input.inputMode = 'numeric';
    if (!input.placeholder) input.placeholder = 'DD/MM/AAAA';
  }

  @HostListener('keydown', ['$event'])
  onKeydown(event: KeyboardEvent): void {
    if (event.ctrlKey || event.metaKey || event.altKey || event.key.length > 1) return; // atajos, flechas, borrar
    if (!/[0-9/]/.test(event.key)) event.preventDefault();
  }
}
