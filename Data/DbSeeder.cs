using MediSlot.Services;
using MediSlot.Models;
using Microsoft.AspNetCore.Identity;

namespace MediSlot.Data;

// Fills the database with dummy data (all doctors, patients and registry entries below are fictional)
public static class DbSeeder
{
    const int Commission = 12;

    public static void Seed(AppDbContext db, LicenseStorage files)
    {
        if (!db.Doctors.Any()) SeedCore(db, files);
        // slots for the next 7 days are built from the doctors' weekly schedules (ScheduleService, run at every start)
    }

    static void SeedCore(AppDbContext db, LicenseStorage files)
    {
        var hasher = new PasswordHasher<User>();

        // ---------- settings + admin ----------
        db.Settings.Add(new AppSetting { CommissionPercent = Commission });
        var admin = new User { FullName = "MediSlot Admin", Email = "admin@medislot.com", Phone = "03111234567", Role = "Admin", IsSuperAdmin = true };   // the main admin
        admin.PasswordHash = hasher.HashPassword(admin, "Admin@123");
        db.Users.Add(admin);

        // ---------- specialties ----------
        var sp = new[]
        {
            new Specialty { Name = "Cardiology",       Icon = "cardiology" },
            new Specialty { Name = "Dermatology",      Icon = "dermatology" },
            new Specialty { Name = "Pediatrics",       Icon = "child_care" },
            new Specialty { Name = "Dentistry",        Icon = "dentistry" },
            new Specialty { Name = "Neurology",        Icon = "neurology" },
            new Specialty { Name = "Gynecology",       Icon = "pregnant_woman" },
            new Specialty { Name = "Orthopedics",      Icon = "orthopedics" },
            new Specialty { Name = "ENT",              Icon = "hearing" },
            new Specialty { Name = "General Medicine", Icon = "stethoscope" },
            new Specialty { Name = "Ophthalmology",    Icon = "visibility" },
            new Specialty { Name = "Psychiatry",       Icon = "psychology" },
            new Specialty { Name = "Gastroenterology", Icon = "gastroenterology" },
        };

        // ---------- hospitals and clinics (Lahore only) ----------
        Hospital H(string name, string area, bool clinic = false) => new() { Name = name, City = "Lahore", Address = area + ", Lahore", IsClinic = clinic };
        var hs = new[]
        {
            /* 0 */ H("Hameed Latif Hospital",              "Garden Town"),
            /* 1 */ H("National Hospital DHA",              "DHA Phase 3"),
            /* 2 */ H("Doctors Hospital & Medical Center",  "Johar Town"),
            /* 3 */ H("Ittefaq Hospital",                   "Model Town"),
            /* 4 */ H("Care Medical Clinic",                "Gulberg", true),
            /* 5 */ H("Skin & Smile Clinic",                "Johar Town", true),
            /* 6 */ H("Shalamar Hospital",                  "Shalimar Link Road"),
            /* 7 */ H("Fatima Memorial Hospital",           "Shadman"),
            /* 8 */ H("Sheikh Zayed Hospital",              "Zahoor Elahi Road"),
            /* 9 */ H("Gulab Devi Hospital",                "Ferozepur Road"),
            /*10 */ H("Wellness Family Clinic",             "Bahria Town", true),
            /*11 */ H("City Eye & ENT Clinic",              "Model Town", true),
        };
        db.Specialties.AddRange(sp);
        db.Hospitals.AddRange(hs);

        var docHash = hasher.HashPassword(new User(), "Doctor@123");
        var doctors = new List<Doctor>();
        var emails = new HashSet<string> { "admin", "ali", "sara" };
        int n = 0;

        // name, title, qualifications, years, fee, rating, reviews, slot minutes, expertise, hospital #, specialty #, gender
        void D(string name, string title, string quals, int yrs, int fee, double rating, int reviews, int mins,
               string expertise, int h, int s, char g)
        {
            n++;
            var parts = name.Replace("Dr. ", "").Split(' ');
            var email = parts[0].ToLower();
            if (!emails.Add(email)) { email = (parts[0] + "." + parts[^1]).ToLower(); emails.Add(email); }

            var pmdc = $"{10000 + n * 137}-P";
            var province = hs[h].City switch { "Karachi" => '4', "Islamabad" => '6', "Peshawar" => '1', _ => '3' };
            var body = (30000000000L + n * 1234567L).ToString("D11");
            var last = g == 'M' ? (n % 2 == 0 ? '1' : '3') : (n % 2 == 0 ? '2' : '4');

            var d = new Doctor
            {
                FullName = name, Title = title, Qualifications = quals, ExperienceYears = yrs, Fee = 10,
                Rating = rating, ReviewCount = reviews, SlotMinutes = mins, Expertise = expertise,
                About = $"{title} with {yrs}+ years of clinical experience at {hs[h].Name}, {hs[h].City}. Known for clear explanations and patient-first care.",
                Hospital = hs[h], Specialty = sp[s],
                User = new User { FullName = name, Email = email + "@medislot.com", Phone = "03210000000", Role = "Doctor", PasswordHash = docHash },
                Gender = g == 'M' ? "Male" : "Female", Cnic = province + body + last, PmdcNumber = pmdc,
                Status = VerificationStatus.Verified, PmdcExpiry = DateTime.Today.AddYears(2),
                Email = email + "@medislot.com", Phone = "03210000000",
                SubmittedAt = DateTime.Now.AddMonths(-6), ReviewedAt = DateTime.Now.AddMonths(-6),
                PayoutMethod = n % 3 == 0 ? "Easypaisa" : "JazzCash", PayoutTitle = name.Replace("Dr. ", ""), PayoutAccount = "0321" + (1000000 + n * 11).ToString("D7")
            };
            doctors.Add(d);
        }

        // ---- Cardiology ----
        D("Dr. Farhan Malik",   "Senior Consultant Cardiologist", "MBBS, FCPS (Cardiology)",  16, 3000, 4.9, 320, 15, "Interventional Cardiology, Hypertension, Angioplasty, Echocardiography, Arrhythmia", 0, 0, 'M');
        D("Dr. Sana Iqbal",     "Consultant Cardiologist",        "MBBS, FCPS (Cardiology)",   9, 2500, 4.7, 180, 30, "Heart Failure, Chest Pain, ECG, Cholesterol", 7, 0, 'F');
        D("Dr. Adeel Hashmi",   "Consultant Cardiologist",        "MBBS, MRCP (UK)",          14, 3200, 4.8, 240, 20, "Heart Attack Care, Cardiac Rehabilitation, Blood Pressure", 6, 0, 'M');
        D("Dr. Mahnoor Sheikh", "Cardiology Specialist",          "MBBS, FCPS (Cardiology)",   8, 2800, 4.6, 120, 20, "Palpitations, Echocardiography, Preventive Cardiology", 9, 0, 'F');
        D("Dr. Rashid Gul",     "Consultant Cardiologist",        "MBBS, FCPS (Cardiology)",  18, 3200, 4.7, 210, 20, "Angiography, Stents, Coronary Artery Disease", 9, 0, 'M');
        // ---- Dermatology ----
        D("Dr. Zainab Tariq",   "Consultant Dermatologist",       "MBBS, FCPS (Dermatology)", 11, 2500, 4.8, 260, 20, "Acne, Eczema, Hair Loss, Skin Allergies, Psoriasis", 1, 1, 'F');
        D("Dr. Imran Qureshi",  "Skin & Laser Specialist",        "MBBS, MCPS (Dermatology)",  8, 2000, 4.5, 140, 20, "Laser Treatment, Pigmentation, Warts, Fungal Infections", 9, 1, 'M');
        D("Dr. Sidra Anwar",    "Cosmetic Dermatologist",         "MBBS, FCPS (Dermatology)",  7, 2200, 4.6, 130, 20, "Anti-Aging, Acne Scars, Botox, Fillers", 5, 1, 'F');
        D("Dr. Noman Abbasi",   "Consultant Dermatologist",       "MBBS, MCPS (Dermatology)", 10, 2000, 4.5, 150, 20, "Vitiligo, Hair Transplant, Eczema, Skin Infections", 10, 1, 'M');
        D("Dr. Farah Jamil",    "Dermatology Specialist",         "MBBS, DDV",                 9, 1800, 4.4, 100, 20, "Dandruff, Fungal Infection, Allergic Rash, Acne", 8, 1, 'F');
        // ---- Pediatrics ----
        D("Dr. Hamza Siddiqui", "Consultant Pediatrician",        "MBBS, FCPS (Pediatrics)",  13, 2000, 4.9, 410, 15, "Child Fever, Vaccination, Newborn Care, Asthma, Growth Issues", 1, 2, 'M');
        D("Dr. Mehwish Raza",   "Pediatric Specialist",           "MBBS, DCH",                 7, 1500, 4.6, 120, 15, "Infant Feeding, Cough & Cold, Allergies, Child Nutrition", 6, 2, 'F');
        D("Dr. Owais Khalid",   "Consultant Pediatrician",        "MBBS, FCPS (Pediatrics)",  12, 1800, 4.7, 280, 15, "Diarrhea, Typhoid, Child Development, Vaccines", 8, 2, 'M');
        D("Dr. Iqra Bashir",    "Child Specialist",               "MBBS, MCPS (Pediatrics)",   6, 1500, 4.5,  90, 15, "Newborn Jaundice, Breastfeeding, Fever in Children", 11, 2, 'F');
        D("Dr. Shahzad Ali",    "Pediatrician",                   "MBBS, DCH",                 9, 1500, 4.4, 110, 15, "Rickets, Anemia in Children, Chest Infection", 0, 2, 'M');
        // ---- Dentistry ----
        D("Dr. Usman Chaudhry", "Dental Surgeon",                 "BDS, FCPS (Oral Surgery)", 10, 2000, 4.7, 200, 30, "Root Canal, Dental Implants, Braces, Tooth Extraction", 0, 3, 'M');
        D("Dr. Hira Naeem",     "Cosmetic Dentist",               "BDS, RDS",                  6, 1800, 4.4,  95, 30, "Teeth Whitening, Veneers, Dental Cleaning, Gum Disease", 7, 3, 'F');
        D("Dr. Danish Rehman",  "Orthodontist",                   "BDS, FCPS (Orthodontics)", 11, 2500, 4.8, 190, 30, "Braces, Aligners, Jaw Alignment, Crooked Teeth", 7, 3, 'M');
        D("Dr. Alina Farid",    "Dental Surgeon",                 "BDS, RDS",                  5, 1500, 4.3,  70, 30, "Tooth Pain, Fillings, Gum Bleeding, Kids Dentistry", 10, 3, 'F');
        // ---- Neurology ----
        D("Dr. Kamran Yousuf",  "Consultant Neurologist",         "MBBS, FCPS (Neurology)",   15, 3500, 4.8, 230, 30, "Migraine, Epilepsy, Stroke, Nerve Pain, Memory Problems", 9, 4, 'M');
        D("Dr. Ayesha Khan",    "Neurologist",                    "MBBS, MRCP (UK)",          12, 3200, 4.7, 175, 30, "Headache, Dizziness, Parkinson's, Sleep Disorders", 6, 4, 'F');
        D("Dr. Faisal Mansoor", "Consultant Neurologist",         "MBBS, FCPS (Neurology)",   13, 3000, 4.6, 140, 30, "Seizures, Numbness, Brain Tumor Follow-up, Stroke Recovery", 2, 4, 'M');
        D("Dr. Bushra Latif",   "Neurology Specialist",           "MBBS, FCPS (Neurology)",    9, 2800, 4.5,  95, 30, "Migraine, Neuropathy, Vertigo, Tremors", 0, 4, 'F');
        // ---- Gynecology ----
        D("Dr. Nadia Farooq",   "Consultant Gynecologist",        "MBBS, FCPS (Gynecology)",  14, 3000, 4.9, 380, 20, "Pregnancy Care, PCOS, Infertility, Menstrual Disorders", 1, 5, 'F');
        D("Dr. Rabia Aslam",    "Gynecologist & Obstetrician",    "MBBS, MCPS",                9, 2200, 4.6, 150, 20, "Antenatal Checkup, C-Section, Family Planning", 6, 5, 'F');
        D("Dr. Samina Akhtar",  "Consultant Gynecologist",        "MBBS, FCPS (Gynecology)",  17, 3200, 4.8, 300, 20, "High-Risk Pregnancy, Fibroids, IVF Counseling", 8, 5, 'F');
        D("Dr. Lubna Hassan",   "Gynecologist",                   "MBBS, MCPS",                8, 2000, 4.5, 105, 20, "Menopause, Ultrasound, Normal Delivery, Irregular Periods", 8, 5, 'F');
        D("Dr. Tahira Naz",     "Obstetrician",                   "MBBS, FCPS (Gynecology)",  11, 2400, 4.6, 130, 20, "Antenatal Care, Gestational Diabetes, Postnatal Care", 2, 5, 'F');
        // ---- Orthopedics ----
        D("Dr. Tariq Mehmood",  "Orthopedic Surgeon",             "MBBS, FCPS (Orthopedics)", 17, 3500, 4.8, 290, 30, "Knee Replacement, Fractures, Sports Injury, Back Pain", 6, 6, 'M');
        D("Dr. Saad Hussain",   "Orthopedic Consultant",          "MBBS, MS (Orthopedics)",    8, 2500, 4.5, 110, 30, "Joint Pain, Arthritis, Spine Problems", 0, 6, 'M');
        D("Dr. Waleed Akram",   "Sports Injury Specialist",       "MBBS, FCPS (Orthopedics)", 10, 3000, 4.7, 160, 30, "ACL Injury, Shoulder Pain, Arthroscopy, Physiotherapy Advice", 2, 6, 'M');
        D("Dr. Jawad Rizvi",    "Orthopedic Surgeon",             "MBBS, FCPS (Orthopedics)", 15, 3200, 4.6, 140, 30, "Hip Replacement, Fractures, Osteoporosis", 7, 6, 'M');
        // ---- ENT ----
        D("Dr. Bilal Anwar",    "ENT Specialist",                 "MBBS, FCPS (ENT)",         10, 2000, 4.6, 165, 15, "Sinusitis, Ear Infection, Tonsils, Hearing Loss, Snoring", 6, 7, 'M');
        D("Dr. Maryam Shah",    "ENT Consultant",                 "MBBS, DLO",                 7, 1800, 4.4,  90, 15, "Throat Pain, Voice Problems, Allergic Rhinitis", 9, 7, 'F');
        D("Dr. Haroon Rasheed", "ENT Surgeon",                    "MBBS, FCPS (ENT)",         12, 2200, 4.7, 170, 15, "Nose Surgery, Ear Surgery, Thyroid, Sleep Apnea", 3, 7, 'M');
        D("Dr. Anam Zafar",     "ENT Specialist",                 "MBBS, MCPS (ENT)",          6, 1600, 4.4,  80, 15, "Ear Wax, Dizziness, Hearing Tests, Tonsillitis", 1, 7, 'F');
        // ---- General Medicine ----
        D("Dr. Khurram Butt",   "Consultant Physician",           "MBBS, FCPS (Medicine)",    14, 2000, 4.7, 350, 15, "Diabetes, Hypertension, Fever, Thyroid, Typhoid", 3, 8, 'M');
        D("Dr. Asma Waheed",    "General Physician",              "MBBS, MRCP (UK)",          10, 1800, 4.6, 220, 15, "Flu, Infections, Diabetes Care, Health Checkup", 4, 8, 'F');
        D("Dr. Yasir Mahmood",  "General Practitioner",           "MBBS",                      6, 1000, 4.3, 160, 15, "Fever, Cough, Stomach Pain, Blood Pressure Check", 10, 8, 'M');
        D("Dr. Nimra Ejaz",     "Family Physician",               "MBBS, FCPS (Family Medicine)", 8, 1200, 4.5, 130, 15, "Family Health, Vaccination, Chronic Disease Care", 11, 8, 'F');
        D("Dr. Zubair Ahmed",   "Consultant Physician",           "MBBS, FCPS (Medicine)",    16, 2200, 4.7, 260, 15, "Diabetes, Kidney Disease, Fever, Liver Disease", 9, 8, 'M');
        D("Dr. Hina Pervez",    "General Physician",              "MBBS",                      5, 1000, 4.2,  75, 15, "Cold & Flu, Weakness, Skin Rash, Minor Infections", 3, 8, 'F');
        // ---- Ophthalmology ----
        D("Dr. Salman Javed",   "Eye Surgeon",                    "MBBS, FCPS (Ophthalmology)", 13, 2500, 4.8, 210, 20, "Cataract, LASIK, Glaucoma, Retina Care", 2, 9, 'M');
        D("Dr. Kiran Mushtaq",  "Eye Specialist",                 "MBBS, FCPS (Ophthalmology)",  9, 2200, 4.6, 150, 20, "Dry Eyes, Squint, Eye Allergy, Glasses Prescription", 8, 9, 'F');
        D("Dr. Zeeshan Tahir",  "Ophthalmologist",                "MBBS, MCPS (Ophthalmology)", 11, 2000, 4.5, 125, 20, "Diabetic Eye Disease, Cataract, Eye Pressure", 1, 9, 'M');
        // ---- Psychiatry ----
        D("Dr. Anila Qazi",     "Consultant Psychiatrist",        "MBBS, FCPS (Psychiatry)",  12, 3000, 4.8, 190, 30, "Depression, Anxiety, Panic Attacks, OCD, Insomnia", 6, 10, 'F');
        D("Dr. Hassan Raza",    "Psychiatrist",                   "MBBS, MCPS (Psychiatry)",   9, 2500, 4.6, 120, 30, "Stress, Addiction Counseling, Mood Disorders", 1, 10, 'M');
        D("Dr. Mariam Saeed",   "Clinical Psychiatrist",          "MBBS, FCPS (Psychiatry)",   7, 2500, 4.5,  85, 30, "Child Behavior, ADHD, Anxiety, Sleep Problems", 7, 10, 'F');
        // ---- Gastroenterology ----
        D("Dr. Atif Nawaz",     "Consultant Gastroenterologist",  "MBBS, FCPS (Gastroenterology)", 14, 3200, 4.8, 220, 20, "Hepatitis, Acidity, Colonoscopy, Endoscopy, Liver Disease", 9, 11, 'M');
        D("Dr. Rubina Hafeez",  "Gastroenterologist",             "MBBS, FCPS (Gastroenterology)", 10, 2800, 4.6, 140, 20, "IBS, Ulcers, Fatty Liver, Constipation", 0, 11, 'F');
        D("Dr. Murtaza Kazmi",  "Liver & Stomach Specialist",     "MBBS, MRCP (UK)",          11, 3000, 4.7, 160, 20, "Hepatitis B & C, Stomach Pain, Bloating, Gallstones", 2, 11, 'M');

        db.Doctors.AddRange(doctors);

        // ---------- doctors waiting for / refused by the admin (so the verification screens are not empty) ----------
        // small placeholder PDF so the demo applications have something to open
        string Demo(string title) => files.Save(System.Text.Encoding.ASCII.GetBytes(
            "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n" +
            "3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 420 200]/Contents 4 0 R/Resources<</Font<</F<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>>>>>>>endobj\n" +
            $"4 0 obj<</Length 60>>stream\nBT /F 18 Tf 40 100 Td (Sample document: {title}) Tj ET\nendstream endobj\ntrailer<</Root 1 0 R>>\n%%EOF"), ".pdf");

        Doctor Pending(string name, string email, string title, string quals, int sIdx, Hospital hosp, string pmdc, string cnic,
                       string gender, VerificationStatus st, string? reason = null) => new()
        {
            FullName = name, Title = title, Qualifications = quals, ExperienceYears = 6, Fee = 10, SlotMinutes = 20,
            Expertise = "General consultation, Follow-up care", About = $"{title} applying to join MediSlot.",
            Hospital = hosp, Specialty = sp[sIdx],
            Email = email, Phone = "03221110000", ApplicantPasswordHash = docHash,   // no account until approved
            Gender = gender, Cnic = cnic, PmdcNumber = pmdc, Status = st,
            PmdcExpiry = DateTime.Today.AddYears(st == VerificationStatus.Unverified ? -1 : 2),
            CnicFrontFile = Demo("CNIC front"), CnicBackFile = Demo("CNIC back"), PmdcCertificateFile = Demo("PMDC certificate"),
            SubmittedAt = DateTime.Now.AddDays(-1), RejectionReason = reason,
            ReviewedAt = st == VerificationStatus.Unverified ? DateTime.Now : null,
            PayoutMethod = "JazzCash", PayoutTitle = name.Replace("Dr. ", ""), PayoutAccount = "03221110000"
        };
        var newClinic = new Hospital { Name = "Green Valley Clinic", City = "Lahore", Address = "Phase 2, Bahria Town, Lahore", IsClinic = true, IsApproved = false };
        db.Doctors.AddRange(
            Pending("Dr. Sobia Anjum",  "sobia@medislot.com",  "Consultant Physician", "MBBS, FCPS (Medicine)", 8, newClinic, "41001-P", "3520100000012", "Female", VerificationStatus.Pending),
            Pending("Dr. Waqas Butt",   "waqas@medislot.com",  "General Practitioner", "MBBS",                  8, hs[4],  "41002-P", "3520100000023", "Male",   VerificationStatus.Pending),
            Pending("Dr. Adnan Malik",  "adnan@medislot.com",  "General Practitioner", "MBBS",                  8, hs[10], "41003-P", "4220100000031", "Male",   VerificationStatus.Pending),
            Pending("Dr. Tehmina Rauf", "tehmina@medislot.com","Pediatric Specialist", "MBBS, DCH",             2, hs[10], "41004-P", "3740100000042", "Female", VerificationStatus.Unverified, "PMDC registration has expired. Please renew it and apply again.")
        );
        db.SaveChanges();

        // ---------- practice locations + weekly schedules ----------
        // Most doctors sit at their hospital only. Every 4th doctor also runs an evening clinic (like a real day: hospital in the morning, own clinic after 5 pm).
        var clinics = new[] { hs[4], hs[5], hs[10], hs[11] };
        var locOf = new Dictionary<int, DoctorLocation>();
        for (var i = 0; i < doctors.Count; i++)
        {
            var doc = doctors[i];
            var twoPlaces = (i + 1) % 4 == 0;
            var main = new DoctorLocation { DoctorId = doc.Id, HospitalId = doc.HospitalId, SlotMinutes = doc.SlotMinutes };
            db.DoctorLocations.Add(main);
            db.SaveChanges();
            locOf[doc.Id] = main;
            if (twoPlaces)
            {
                foreach (var day in new[] { 1, 2, 3, 4, 5 })
                    db.ScheduleBlocks.Add(new ScheduleBlock { DoctorLocationId = main.Id, Day = day, StartTime = TimeSpan.FromHours(10), EndTime = TimeSpan.FromHours(14) });
                var clinic = clinics.First(c => c.Id != doc.HospitalId);
                var second = new DoctorLocation { DoctorId = doc.Id, HospitalId = clinic.Id, SlotMinutes = doc.SlotMinutes };
                db.DoctorLocations.Add(second);
                db.SaveChanges();
                foreach (var day in new[] { 1, 2, 3, 4, 5, 6 })
                    db.ScheduleBlocks.Add(new ScheduleBlock { DoctorLocationId = second.Id, Day = day, StartTime = TimeSpan.FromHours(17), EndTime = TimeSpan.FromHours(21) });
            }
            else
            {
                foreach (var day in new[] { 1, 2, 3, 4, 5, 6 })
                {
                    db.ScheduleBlocks.Add(new ScheduleBlock { DoctorLocationId = main.Id, Day = day, StartTime = TimeSpan.FromHours(10), EndTime = TimeSpan.FromHours(13) });
                    db.ScheduleBlocks.Add(new ScheduleBlock { DoctorLocationId = main.Id, Day = day, StartTime = TimeSpan.FromHours(16), EndTime = TimeSpan.FromHours(20.5) });
                }
            }
            db.SaveChanges();
        }

        // ---------- demo patients + booking history ----------
        User Patient(string name, string email, string phone)
        {
            var u = new User { FullName = name, Email = email, Phone = phone, Role = "Patient", CreatedAt = DateTime.Now.AddMonths(-3) };
            u.PasswordHash = hasher.HashPassword(u, "Patient@123");
            db.Users.Add(u);
            return u;
        }
        var ali = Patient("Ali Raza", "ali@medislot.com", "03001234567");
        var sara = Patient("Sara Khan", "sara@medislot.com", "03339876543");
        db.SaveChanges();

        int tid = 0;
        Appointment Hist(User patient, string docName, int daysAgo, int hour, AppointmentStatus status, PaymentStatus pay, string method = "JazzCash")
        {
            var doc = db.Doctors.First(d => d.FullName == docName);
            var start = DateTime.Today.AddDays(-daysAgo).AddHours(hour);
            var slot = new Slot { Doctor = doc, Location = locOf[doc.Id], StartTime = start, EndTime = start.AddMinutes(doc.SlotMinutes), IsBooked = status != AppointmentStatus.Cancelled };
            var commission = doc.Fee * Commission / 100;
            var appt = new Appointment
            {
                Patient = patient, Doctor = doc, Slot = slot, Phone = patient.Phone, Fee = doc.Fee,
                CommissionPercent = Commission, CommissionAmount = commission, DoctorEarning = doc.Fee - commission,
                Status = status, PaymentStatus = pay, CreatedAt = start.AddDays(-2)
            };
            db.Appointments.Add(appt);
            db.SaveChanges();
            tid++;
            db.Payments.Add(new Payment
            {
                AppointmentId = appt.Id, Amount = doc.Fee, Method = method, CardLast4 = method == "Card" ? "4242" : null, CnicLast6 = method == "Card" ? null : "123456",
                SenderAccount = method == "Card" ? "Card ending 4242" : patient.Phone, TransactionId = $"TXN{tid:D6}", Status = PaymentRequestStatus.Approved, PaidAt = appt.CreatedAt.AddMinutes(6),
                RefundReference = pay == PaymentStatus.Refunded ? $"RF{tid:D6}" : null,
                RefundedAt = pay == PaymentStatus.Refunded ? appt.CreatedAt.AddDays(1) : null
            });
            db.SaveChanges();
            return appt;
        }

        var paid = Hist(ali, "Dr. Zainab Tariq", 20, 17, AppointmentStatus.Completed, PaymentStatus.PaidOut, "Easypaisa");
        var payout = new Payout
        {
            DoctorId = paid.DoctorId, Amount = paid.DoctorEarning, AppointmentCount = 1, Method = "JazzCash",
            Account = paid.Doctor.PayoutAccount, Reference = "PO000001", CreatedAt = DateTime.Now.AddDays(-17)
        };
        db.Payouts.Add(payout);
        db.SaveChanges();
        paid.PayoutId = payout.Id;

        // one reviewed visit (the Hamza Siddiqui visit below is left unreviewed so you can try "Rate this visit")
        db.Reviews.Add(new Review { AppointmentId = paid.Id, DoctorId = paid.DoctorId, PatientId = ali.Id, Rating = 5, Comment = "Very patient and explained everything clearly. My skin has improved a lot.", CreatedAt = DateTime.Now.AddDays(-19) });
        paid.Doctor.Rating = (paid.Doctor.Rating * paid.Doctor.ReviewCount + 5) / (paid.Doctor.ReviewCount + 1);
        paid.Doctor.ReviewCount++;
        db.SaveChanges();

        Hist(ali, "Dr. Hamza Siddiqui", 5, 18, AppointmentStatus.Completed, PaymentStatus.Payable);                 // visit done, admin still has to pay the doctor
        Hist(ali, "Dr. Bilal Anwar", 12, 16, AppointmentStatus.Cancelled, PaymentStatus.Refunded, "Card");           // cancelled and refunded
        Hist(ali, "Dr. Farhan Malik", 1, 11, AppointmentStatus.Confirmed, PaymentStatus.Held);                       // visit time passed: doctor can mark it completed
        Hist(sara, "Dr. Nadia Farooq", 1, 12, AppointmentStatus.Confirmed, PaymentStatus.Held, "Easypaisa");
        Hist(sara, "Dr. Usman Chaudhry", 2, 15, AppointmentStatus.Cancelled, PaymentStatus.RefundDue);               // admin has to send this refund
        db.SaveChanges();

        // build the next 7 days of slots, then mark about a quarter as already taken by "other patients"
        new MediSlot.Services.ScheduleService(db).ExtendAllAsync().GetAwaiter().GetResult();
        var rng = new Random(7);
        foreach (var slot in db.Slots.Where(x => x.StartTime > DateTime.Now && !x.IsBooked).ToList())
            if (rng.NextDouble() < 0.25) slot.IsBooked = true;
        db.SaveChanges();
    }
}
