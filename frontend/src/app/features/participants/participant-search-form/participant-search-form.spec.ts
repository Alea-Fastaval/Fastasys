import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { assert, describe, it, expect } from 'vitest';
import { CriteriaSearchStep } from '@shared/types';
import { ParticipantSearchFormComponent, newSearchForm, toSearchStep } from './participant-search-form';

describe('toSearchStep (the Infosys search box)', () => {
  it('sends nothing for an untouched box: a new "And" search for everyone', () => {
    expect(toSearchStep(newSearchForm())).toEqual({ criteria: {}, logic: 'And', combination: 'New' });
  });

  it('sends only the fields that have a value, with ja/nej as true/false', () => {
    const form = {
      ...newSearchForm(),
      firstName: 'Anna',
      isNoShow: 'nej' as const,
      superHero: 'ja' as const,
      categoryId: 2,
      desiredActivities: 0,
      activityLanguages: ['English' as const],
      logic: 'Or' as const,
      combination: 'Difference' as const,
    };

    expect(toSearchStep(form)).toEqual({
      criteria: {
        firstName: 'Anna',
        isNoShow: false,
        superHero: true,
        categoryId: 2,
        desiredActivities: 0,
        activityLanguages: ['English'],
      },
      logic: 'Or',
      combination: 'Difference',
    });
  });

  it('sends the check-in status separately from the legacy check-in time', () => {
    expect(toSearchStep({ ...newSearchForm(), isCheckedIn: 'ja' }).criteria).toEqual({ isCheckedIn: true });
    expect(toSearchStep({ ...newSearchForm(), isCheckedIn: 'nej', checkedInAt: '2027-03-24' }).criteria).toEqual({
      isCheckedIn: false,
      checkedInAt: '2027-03-24',
    });
  });

  it('sends the Indgang rows set to ja or nej, in ticket type id order', () => {
    const form = { ...newSearchForm(), tickets: { 9: 'nej' as const, 2: 'ja' as const, 5: '' as const } };

    expect(toSearchStep(form).criteria).toEqual({
      tickets: [
        { ticketTypeId: 2, has: true },
        { ticketTypeId: 9, has: false },
      ],
    });
    expect(toSearchStep({ ...newSearchForm(), tickets: { 5: '' } }).criteria).toEqual({});
  });

  it('sends Før/Efter/Samme only with a birth date', () => {
    expect(toSearchStep({ ...newSearchForm(), birthDateRange: 'After' }).criteria).toEqual({});
    expect(toSearchStep({ ...newSearchForm(), birthDate: '2000-01-01', birthDateRange: 'After' }).criteria).toEqual({
      birthDate: '2000-01-01',
      birthDateRange: 'After',
    });
  });
});

describe('ParticipantSearchFormComponent', () => {
  it('sends the search when "Søg" is pressed', async () => {
    await TestBed.configureTestingModule({
      imports: [ParticipantSearchFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(ParticipantSearchFormComponent);
    fixture.componentRef.setInput('categories', [{ id: 1, name: 'Deltager' }]);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .match('/assets/i18n/en.json')
      .forEach(req => req.flush({}));
    expect(fixture.componentInstance.categories).toEqual([{ id: 1, name: 'Deltager' }]);
    const sent: CriteriaSearchStep[] = [];
    fixture.componentInstance.searched.subscribe(step => sent.push(step));

    fixture.componentInstance.form().city = 'Aarhus';
    const form = fixture.nativeElement as HTMLElement;
    const danish = form.querySelector<HTMLInputElement>('input[name="languageDanish"]');
    assert(danish);
    danish.click();
    form.querySelector<HTMLButtonElement>('button[type=submit]')?.click();

    expect(sent).toEqual([
      { criteria: { city: 'Aarhus', activityLanguages: ['Danish'] }, logic: 'And', combination: 'New' },
    ]);
    // "Reset" searches instead of clearing in Infosys; it is left out until that is decided
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('Reset');
    // No ticket types, no Indgang section; the Mad section is left out (Fastasys's food is main's model)
    expect((fixture.nativeElement as HTMLElement).querySelector('fieldset.tickets')).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('fieldset.meals')).toBeNull();
  });

  it('adds only selected ticket filters, supports no, and makes removed tickets available again', async () => {
    await TestBed.configureTestingModule({
      imports: [ParticipantSearchFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(ParticipantSearchFormComponent);
    fixture.componentRef.setInput('ticketTypes', [
      { id: 1, name: 'Indgang - Partout', day: '2027-03-24', kind: 'Entrance', isAllConvention: true },
      { id: 3, name: 'Indgang - Enkelt', day: '2027-03-25', kind: 'Entrance', isAllConvention: false },
      { id: 4, name: 'Alea medlemskab', day: '2027-03-24', kind: 'AleaMembership', isAllConvention: false },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const names = () =>
      [...page.querySelectorAll('#participant-search-ticket-type option')]
        .slice(1)
        .map(option => option.textContent?.trim());
    expect(names()).toEqual(['Indgang - Partout', 'Indgang - Enkelt common.weekdaysShort.Thursday', 'Alea medlemskab']);
    expect(page.querySelectorAll('select.ticket-choice')).toHaveLength(0);

    const add = async (label: string) => {
      const picker = page.querySelector<HTMLSelectElement>('#participant-search-ticket-type');
      assert(picker);
      const option = [...picker.options].find(row => row.textContent?.trim() === label);
      assert(option);
      picker.value = option.value;
      picker.dispatchEvent(new Event('change'));
      fixture.detectChanges();
      page.querySelector<HTMLButtonElement>('.add-ticket-filter button')?.click();
      fixture.detectChanges();
      await fixture.whenStable();
    };
    await add('Indgang - Partout');
    await add('Alea medlemskab');
    expect(names()).toEqual(['Indgang - Enkelt common.weekdaysShort.Thursday']);

    const choices = page.querySelectorAll<HTMLSelectElement>('select.ticket-choice');
    expect(choices).toHaveLength(2);
    choices[1].selectedIndex = 1;
    choices[1].dispatchEvent(new Event('change'));
    expect(toSearchStep(fixture.componentInstance.form()).criteria.tickets).toEqual([
      { ticketTypeId: 1, has: true },
      { ticketTypeId: 4, has: false },
    ]);

    page.querySelector<HTMLButtonElement>('.remove-ticket-filter button')?.click();
    fixture.detectChanges();
    expect(names()).toContain('Indgang - Partout');
    expect(toSearchStep(fixture.componentInstance.form()).criteria.tickets).toEqual([{ ticketTypeId: 4, has: false }]);
  });
});
