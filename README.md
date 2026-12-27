# MediSlot (ASP.NET Core MVC + EF Core + SQLite) - Appointment Booking Automation System

## Run
1. Install the .NET 8 SDK
2. In this folder run:  dotnet run
3. Open the URL shown in the terminal (e.g. http://localhost:5000)

The database (medislot.db) is created and filled with dummy data on first run.
IMPORTANT: the schema changed in this version. Stop the app, DELETE medislot.db (and App_Data if it exists), run again.

There is ONE login page. The role (patient / doctor / admin) is stored on the account, so the app knows who you are from your email + password
and sends you to the right portal. Nothing is guessed from the email address.
Patients verify their email with a code when they create the account, and all accounts complete a 6-digit email OTP verification step when logging in (2FA).

## Roles
**Patient** - sign up (email code), search doctors (illness / name / specialty / hospital), pick a slot, pay, see appointments, rate completed visits,
reschedule or get a refund when a doctor cancels. Patients cannot cancel a paid appointment.
**Doctor** - sign up with full credentials, wait for verification, then dashboard, appointments (mark completed, or cancel with a reason), slots, earnings, reviews, profile.
**Admin** - dashboard, doctor verification, users, payments received, refunds, doctor payouts, commission setting.
Only the MAIN admin (admin@medislot.com) can add or suspend other admins. Admins added by the main admin can do everything else but cannot add admins.

## Going live: what you must connect (the admin dashboard shows the status of each)
The code for all three is finished, but each needs an account/credentials that only you can create. Until you add them the app runs in demo mode.

### 1. Email codes (patient sign-up & login 2FA)
appsettings.json -> "Email": Host, Port, User, Password, From, EnableSsl. Example with Gmail: turn on 2-step verification on the Google account, create an
"App password", then Host = smtp.gmail.com, Port = 587, User = the Gmail address, Password = the 16-character app password, From = the same address, EnableSsl = true.
(Any SMTP service works: Brevo, SendGrid, Mailgun, your hosting mail.) Keep real passwords out of the file: use `dotnet user-secrets set "Email:Password" "..."`.
Without Host, no email is sent and the code is printed in the server console. "Email:ShowCodeOnScreen" can show it on the page for demos (default false).

### 2. WhatsApp reminders
Every minute the app sends ONE reminder to the patient and ONE to the doctor when an appointment starts within the next hour (a reschedule resets it).
Needs the WhatsApp Business Cloud API (Meta): a Meta business account, a WhatsApp phone number, a permanent access token and one approved message template
(name `appointment_reminder`, English, category Utility, body: "Hello {{1}}, this is a MediSlot reminder: {{2}} is {{3}}.").
Fill "WhatsApp": PhoneNumberId and AccessToken. Without them nothing is sent (the console logs "simulated").

### 3. Payments
JazzCash / Easypaisa: the patient enters the mobile number and the last 6 digits of the CNIC registered on the account, MediSlot sends a payment request to the app, the patient approves it
there (5 minutes) and the booking is confirmed. Card: the card is charged immediately and the booking is confirmed (no app approval).
This needs merchant accounts (JazzCash / Easypaisa merchant APIs, and a card gateway such as Safepay or PayFast, or one aggregator for all). Write one class implementing
IPaymentGateway (Services/PaymentGateway.cs), register it in Program.cs instead of SimulatedPaymentGateway, and have the provider's callback call
BookingService.ResolvePaymentAsync(paymentId, approved). Demo mode: waiting page has "Approve in app / Decline" buttons (appsettings Payments:Simulate); the card
number 4000 0000 0000 0002 is declined, other valid card numbers (e.g. 4242 4242 4242 4242) are accepted.
CARD SECURITY: MediSlot never stores the card number, expiry or CVV (only the last 4 digits for the receipt) and does not log them. For production use the gateway's hosted
card fields so card data never reaches your server at all (PCI-DSS).

## Money flow
1. Patient picks a slot -> payment page (slot held 15 minutes). 2. Pays with JazzCash / Easypaisa (in-app approval) or a card. Money is "Held" by MediSlot.
3. Doctor completes the visit -> MediSlot keeps the commission (12% default, admin can change) and the rest becomes "Payable".
4. Admin -> Doctor payouts: sends the doctor's share to the doctor's registered account (JazzCash / Easypaisa / bank + bank name) and records the reference.
5. Only the doctor can cancel a paid appointment. The patient then sees TWO options: pick a free slot the same day (no new payment) OR get a refund.
   A booking not rescheduled by the end of its day becomes a refund automatically. Refunds: admin -> Payments received -> Refunds due.

## Doctor verification
Doctors sign up with CNIC, PMDC number, PMDC expiry date and three uploads (CNIC front, CNIC back, PMDC certificate). This only saves an application: no login account exists yet.
The admin compares the documents with the form (CNIC number, full name, certificate not expired) and clicks Approve or Reject. There is no check against the external PMDC website.
- pending: waiting in the admin queue.
- verified: approved; the doctor's account is created and the profile is visible to patients.
- unverified: rejected with a reason (emailed, and shown at login). No account is created; the doctor can apply again.

CNIC numbers and uploaded documents are encrypted (AES-256-GCM). The key is created on first run at App_Data/keys/medislot.key: keep it with the database and do not share it.
After updating from an older version, delete the old database file once so the new tables are created.

## Practice locations & weekly schedules (doctor portal -> My profile -> Manage locations & timings)
A doctor can sit at several places, each with its own weekly schedule, e.g. a hospital Mon-Fri 10:00-14:00 and their own clinic Mon-Sat 17:00-21:00.
Per location: choose a listed hospital/clinic or add your own clinic (Lahore), pick minutes per visit (15/20/30), and set up to two sittings for each weekday
(leave a day empty for a day off). The app refuses overlapping sittings, also across two different places (a doctor cannot be in two places at once).
Saving rebuilds the free slots for the next 7 days; appointments that are already booked are never touched. Patients choose the location on the doctor's page and then
see only the days and times of that place. A rolling 7-day window of slots is topped up every hour. A newly verified doctor starts with Mon-Sat 10:00-14:00 at their
main hospital and can change it. A location cannot be removed while it still has upcoming appointments.

## Reviews & ratings
After a visit is completed the patient can rate it (1-5 stars + comment) and edit it later. Ratings update the doctor's average, show on the doctor's page and in the doctor portal.

## Dummy data
12 specialties, 12 hospitals/clinics in Lahore, 51 verified doctors (fictional names, PMDC numbers and CNICs; every 4th doctor also has an evening clinic as a second location), 3 pending and 1 unverified application,
2 patients with booking history. Slots are generated for the next 7 days on every start.

## Structure
Models/ Data/ Services/ (BookingService, DoctorService, SignupOtpService, ReminderService, ReviewService, senders)  Controllers/  Views/
