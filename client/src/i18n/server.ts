import type { Language } from './index';

/** The messages that the server gives for single fields, in Finnish. A test checks that none is missing. */
export const finnish: Record<string, string> = {
  'This is required.': 'Tämä tieto tarvitaan.',
  'Control characters are not allowed.': 'Ohjausmerkkejä ei voi käyttää.',
  'This is not an email address.': 'Tämä ei ole sähköpostiosoite.',
  'This password is too easy to guess.': 'Tämä salasana on liian helppo arvata.',
  'The current password is wrong.': 'Nykyinen salasana on väärin.',
  'The setup code is wrong.': 'Käyttöönottokoodi on väärin.',
  'The password or the code is wrong.': 'Salasana tai koodi on väärin.',
  'The language is en or fi.': 'Kieli on en tai fi.',
  'Choose a file that is not empty.': 'Valitse tiedosto, joka ei ole tyhjä.',
  'The expiry date is before the collection date.': 'Voimassaolo päättyy ennen keräyspäivää.',
  'The date must be in the future.': 'Päivän pitää olla tulevaisuudessa.',
  'Write the reason.': 'Kirjoita perustelu.',
  'Write the exact name of the organisation.': 'Kirjoita organisaation nimi täsmälleen.',
  'Unknown template.': 'Mallipohjaa ei löydy.',
  'Unknown assessment.': 'Katselmusta ei löydy.',
  'Unknown category.': 'Osa-aluetta ei löydy.',
  'Unknown control.': 'Kontrollia ei löydy.',
  'Unknown control, or the assessment is completed.': 'Kontrollia ei löydy, tai katselmus on jo valmis.',
  'Unknown evidence.': 'Näyttöä ei löydy.',
  'Unknown risk.': 'Riskiä ei löydy.',
  'Unknown person.': 'Henkilöä ei löydy.',
  'Unknown format.': 'Tuntematon muoto.',
  'Unknown state.': 'Tuntematon tila.',
  'Unknown value.': 'Tuntematon arvo.',
  'Unknown sort.': 'Tuntematon järjestys.',
  'Unknown decision.': 'Tuntematon päätös.',
  'Choose the assessment.': 'Valitse katselmus.',
  'Choose the assessment to compare with.': 'Valitse katselmus, johon verrataan.',
  'The format is pdf, csv or json.': 'Muoto on pdf, csv tai json.',
  'Actions are verified together with their risk.': 'Toimenpiteet varmistetaan yhdessä riskin kanssa.',
  'This person is not a member of the organisation.': 'Henkilö ei kuulu organisaatioon.',
  'Give all five names or none.': 'Anna kaikki viisi nimeä tai ei yhtään.',
  'The year must be between 2000 and 2100.': 'Vuoden pitää olla väliltä 2000–2100.',
  'This is not a web address.': 'Tämä ei ole verkko-osoite.',
  'The address must begin with https://.': 'Osoitteen pitää alkaa https://.',
  'The server does not allow connections to this address.': 'Palvelin ei salli yhteyttä tähän osoitteeseen.',
  'Choose at least one event.': 'Valitse ainakin yksi tapahtuma.',
  'Choose from 1 to 200 actions.': 'Valitse 1–200 toimenpidettä.',
  'The secret must be at least 16 bytes in base64.': 'Salaisuuden pitää olla vähintään 16 tavua base64-muodossa.',
  'The request is not valid.': 'Tiedoissa on virhe.',
};

const patterns: [RegExp, string][] = [
  [/^At most (\d+) characters\.$/, 'Enintään $1 merkkiä.'],
  [/^The password needs at least (\d+) characters\.$/, 'Salasanassa pitää olla vähintään $1 merkkiä.'],
  [/^The code (.+) is there twice\.$/, 'Tunnus $1 on listalla kahdesti.'],
  [/^A template has from 1 to (\d+) controls\.$/, 'Mallipohjassa on 1–$1 kontrollia.'],
  [/^A whole number from (-?\d+) to (\d+)\.$/, 'Kokonaisluku väliltä $1–$2.'],
];

export function serverMessage(message: string, language: Language): string {
  if (language === 'en') return message;
  const known = finnish[message];
  if (known) return known;
  const pattern = patterns.find(([expression]) => expression.test(message));
  // English never gets into the Finnish pages, not even from a server that is newer than this page.
  return pattern ? message.replace(pattern[0], pattern[1]) : 'Tiedoissa on virhe.';
}
