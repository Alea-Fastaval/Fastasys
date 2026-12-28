# Email template catalogue

The Fastasys catalogue contains plain-text, Danish and English ports for 18 Infosys mail template families or distinct variants, plus the native staff account welcome template. The descriptions below distinguish the original message or intended trigger from the behaviour of this feature. **Listing, editing and previewing templates does not send anything.** The native staff account welcome template can be submitted via the explicitly configured SMTP flow on user creation. There is no scheduler or automatic migration of historical mail.

Original sources were reviewed at [Infosys b6225c4](https://github.com/Alea-Fastaval/Infosys/tree/b6225c471951bddaf592a8c61fb1bbaea5a446d6). Every catalogue entry includes its source path(s). The template editor uses the versioned catalogue as revision zero and saves a per-language database override. The migration registers the assignable `email_template_edit` privilege; administrators can already edit under the existing Admin role and the migration does not grant privileges to other roles. New or existing staff with newly assigned permissions should sign in again to refresh their claims.

## Template families and provenance

| Catalogue entry | Infosys source | Original behaviour and current status |
|---|---|---|
| Signup confirmation | `participant/sendsignupemail*.phtml` | On successful confirm or staff resend; preserve registered choices, balance, change deadline, conditional photo-upload message and practical summary. |
| Junior and Junior reserve confirmations | Danish conditional sections of `participant/sendsignupemail.phtml` | Respect active place vs reserve queue, Junior arrival/contact/choice details and parent payment guidance; English copies are translations of the Danish branches, absent as independent branches in the original English file. |
| Participant code recovery | `participant/sendpasswordemail*.phtml` | Participant-initiated recovery; retain a secure reset link and unsolicited-message guidance, not the old token calculation. |
| Staff password reset | `index/passwordresetemail.phtml` | Separate staff reset link, service name and expiration; Danish copy is a translation. |
| Payment confirmation | `mail/payment_confirm_mail_*.phtml` | Receipt after verified online payment, not reservation/draft receipt. |
| Photo reminder | `photo/sendphotouploadreminder*.phtml` | Staff-triggered mail for qualifying organizers; preserve crop guidance, deadline, and safe upload link. The preview wrapper is a page, not another message. |
| Setup | `mail/setup_mail_*.phtml` | Historical/disabled. Preserve setup check-in, timing, food/allergy, coordination and accommodation sections without carrying forward personal contact numbers or outdated dates. |
| Evaluation and historical review | `mail/evaluation_mail_*.phtml`, `participant/review*.phtml` | Two old disabled batches. Preserve both catalogue entries and the language links and optional organizer introduction. |
| Welcome and programme update | `participant/welcomemail*.phtml` and disabled `scripts/send_see_details_mail.php` | Historical/disabled programme mail and correction. Preserve check-in, the live participant sheet, actual assignments, and slots for programme, practical information and corrections. App availability, check-in hours and operational contacts need current copy. |
| Passcode correction | `mail/fixpass_mail_*.phtml` | Historical/disabled; keep only a reference with a reset link, not an automatic password change or a plaintext credential. |
| Regular, overdue, second and final payment reminders; cancellation | `participant/{paymentreminderregular,paymentreminderlate,secondpaymentreminder,finalpaymentreminder,paymentreminderannulled}-*.phtml` | Historical/reference. Keep expiry, outstanding balance and cancellation as separate business states; do not activate any reminder or infer rules from old copy. The cancellation message previously sat under the cancellation action, not regular reminders. |

Paths above are relative to Infosys `include/templates`, except the separate script. These are editorial ports, not a byte-for-byte import of PHP. The banking details, fees, payment provider, deprecated redirects, old survey/form URLs, event dates and personal addresses in legacy files are not copied as live defaults. The old HTML tables, logos and CSS are represented as plain paragraphs, headings and lists; mail clients may later have a reviewed shared layout. PHP, conditional code, real participant material, disabled bulk triggers, and historical credential exposure are deliberately not imported. The standalone script is related historical material, not restored as a runnable flow.

### Before delivery is connected

- Confirm approved wording, year-specific dates and contact details, and the actual sender, especially for Junior and reserve list.
- Build a typed summary from the **saved** signup. Explicitly decide which personal fields are appropriate to email, e.g. postal address and mobile should not silently be copied from Infosys. Preserve normal vs partial/already-paid payment display, optional photo and the relevant practical/organizer, entrance and sleeping, food, Hero Force/setup, activity, wear, extra and total sections. Future delivery must choose the correct state and substitute permitted values without reviving old PHP conditionals, links or credentials.
- Configure the shipping/send policy separately in #153. In particular use independently authorized and safe receipt (#152), participant sheet (#154), photo and staff/participant recovery flows. Bind one-time links to their specific audience and expiry, retain existing resend controls and ensure status-aware session handling and idempotent mail delivery. Historical/reference templates are not runnable.
- Historic workflow text is reviewable and editable, not approved for current events merely because it appears in the catalogue. No signal to send is saved by an editor change.

## API

All endpoints are under `/api/management/email-templates` and require administrator access or `email_template_edit`:

- `GET /`: catalogue keys, categories, original/new reference status and version languages.
- `GET /{key}/{lang}`: current version, source paths and token definitions.
- `PUT /{key}/{lang}`: save subject/body with the last-read revision. Missing/invalid revisions are rejected; concurrent overrides return HTTP 409.
- `POST /{key}/{lang}/preview`: validate and substitute fixed synthetic examples only. Results are plain text and must be displayed as text, not inserted as HTML. No real records are looked up.

Placeholders use the exact form `{{tokenName}}`. Only explicitly allowed placeholders are accepted, and the subject only accepts public year/service-name substitutions. The catalogue marks mandatory tokens for each template. Subject limit: 200 chars, one line; body limit: 20,000 chars. There is no executable expression, PHP, user-supplied preview value or send control.
