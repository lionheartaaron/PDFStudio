---
title: Application Form
---

# Application Form

A worked example of every field type PDFStudio can put in a PDF. Edit the labels, keep the markers,
and export — each `[[…]]` becomes a real, fillable field.

## Applicant

| | |
|---|---|
| Full name | [[text: name size=280x24 required]] |
| Email | [[text: app_email size=280x24 required]] |
| Phone | [[text: app_phone size=200x24]] |
| Date of birth | [[text: dob size=150x24]] |

Address

[[text: app_address size=470x60 multiline]]

## Position

| | |
|---|---|
| Applying for | [[text: position size=300x24 required]] |
| Reference | [[text: reference size=180x24]] |
| Available from | [[text: available_from size=150x24]] |
| Basis | [[choice: work_basis; Full time, Part time, Contract, Internship]] |
| Right to work | [[choice: right_to_work; Yes, Yes with a visa, No]] |

## Why you

Tell us, in your own words, why you are a good fit.

[[text: statement size=470x140 multiline required]]

## Anything we should know

[[check: needs_adjustments]] &nbsp;I need adjustments to take part in the interview.

If you ticked the box, what would help?

[[text: adjustments size=470x60 multiline]]

[[check: heard_referral]] &nbsp;I was referred by someone who works here — [[text: referrer size=200x24]]

## Declaration

[[check: declaration_true required]] &nbsp;Everything I have written here is true and complete.

[[check: declaration_contact]] &nbsp;You may contact my referees before making an offer.

[[check: declaration_privacy required]] &nbsp;I have read the privacy notice and agree to my data being processed.

## Signature

[[sign: applicant_signature size=260x70]]

| | |
|---|---|
| Signed by | [[text: applicant_sign_name size=240x24 required]] |
| Date | [[text: applicant_sign_date size=150x24 required]] |

---

### The field markers used above

| Marker | Becomes |
|--------|---------|
| `[[text: name]]` | A single-line text box |
| `[[text: notes multiline size=470x140]]` | A text area |
| `[[check: agree]]` | A checkbox |
| `[[choice: basis; Full time, Part time]]` | A dropdown |
| `[[sign: applicant]]` | A signature block |

Add `required`, `readonly`, `value=…` or `size=WxH` to any of them. Delete this section before you
send the form out.
