import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { axeViolations } from '../../testing/axe';
import { PpCheckbox } from '../checkbox/checkbox';
import { PpTextField } from '../text-field/text-field';
import { PpFieldMessage } from './field-message';

@Component({
  imports: [PpCheckbox, PpFieldMessage, PpTextField],
  template: `
    <input
      pp-text-field
      id="line"
      aria-label="Ingredient 2"
      aria-describedby="line-message"
      [aria-invalid]="tone() === 'danger'"
    />
    <pp-field-message messageId="line-message" [tone]="tone()" [message]="message()" />
    <pp-checkbox
      id="pick"
      label="1 / 2 cup milk"
      hint="From the pasted list."
      aria-describedby="pick-message"
    />
    <pp-field-message messageId="pick-message" tone="warning" message="We couldn't read it." />
  `,
})
class Host {
  readonly tone = signal<'danger' | 'warning'>('warning');
  readonly message = signal("We couldn't read the amount in this line.");
}

describe('PpFieldMessage (PP4.14)', () => {
  async function render() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    return { fixture, root, host: fixture.componentInstance };
  }

  it('describes the control it is about, and says its tone in words, not color alone', async () => {
    const { fixture, root, host } = await render();
    const message = root.querySelector('#line-message')!;
    expect(root.querySelector('#line')!.getAttribute('aria-describedby')).toBe('line-message');
    expect(message.getAttribute('data-tone')).toBe('warning');
    expect(message.textContent!.replace(/\s+/g, ' ').trim()).toBe(
      "Warning: We couldn't read the amount in this line.",
    );
    // A warning asks for a look; it never marks the control invalid.
    expect(root.querySelector('#line')!.getAttribute('aria-invalid')).toBeNull();

    host.tone.set('danger');
    host.message.set('Keep this to 500 characters.');
    await fixture.whenStable();
    expect(message.textContent!.replace(/\s+/g, ' ').trim()).toBe(
      'Error: Keep this to 500 characters.',
    );
    expect(root.querySelector('#line')!.getAttribute('aria-invalid')).toBe('true');
  });

  it('lets a checkbox be described by a line beside it, after its own hint', async () => {
    const { root } = await render();
    const box = root.querySelector<HTMLInputElement>('#pick input')!;
    const ids = box.getAttribute('aria-describedby')!.split(' ');
    expect(ids).toHaveLength(2);
    expect(root.querySelector(`#${ids[0]}`)!.textContent).toBe('From the pasted list.');
    expect(ids[1]).toBe('pick-message');
  });

  it('has no accessibility violations in either tone', async () => {
    const { fixture, root, host } = await render();
    expect(await axeViolations(root)).toEqual([]);
    host.tone.set('danger');
    await fixture.whenStable();
    expect(await axeViolations(root)).toEqual([]);
  });
});
