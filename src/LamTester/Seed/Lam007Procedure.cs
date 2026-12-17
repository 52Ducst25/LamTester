using System.Collections.Generic;
using LamTester.Model;

namespace LamTester.Seed
{
    /// <summary>
    /// Quy trình mặc định cho board 810-231016-007 theo TPI 510-231016-007 rev B (Draft V5)
    /// và tài liệu bàn giao "LAM 007 – Test plug &amp; Functional test".
    /// Chỉ gồm TPI bước 34–148 (mục 9.1.3–9.8, có các bước gửi lệnh UUT bằng Termite). Không gồm lập trình PSoC/FPGA
    /// (bước 1–33, board đã được lập trình trước) và test cao áp 9.9 (bước 149–157).
    /// Bản đầy đủ cũ (bước P1–157) được lưu ở quy_trinh\LAM007_day_du_TPI_buoc_P1-157.xml, Admin nhập lại được bằng "Import XML".
    /// Dùng khi database còn trống (phiên bản 1), hoặc để thêm phiên bản mới thay bản do chương trình cũ tạo mà Admin chưa sửa
    /// (ProcedureRepo.EnsureBuiltInProcedure). Admin đã sửa thì không đụng vào.
    /// </summary>
    public static class Lam007Procedure
    {
        public const string Name = "LAM007";

        // Phản hồi giả lập (chỉ dùng khi bật chế độ GIẢ LẬP)
        private const string SimBoardVersion = "ACK\r\nVERSION=7\r\n_RDY\r\n";
        private const string SimRobotVersion = "ACK\r\nRobot uC VERSION 2.00\r\n_RDY\r\n";
        private const string SimFanOn = "ACK\r\nFan1 6000 Fan2 5700\r\n_RDY\r\n";
        private const string SimFanOff = "ACK\r\nFan1 0 Fan2 0\r\n_RDY\r\n";

        private const string FanNonZero = @"Fan\s*1\s*[:=]?\s*[1-9]\d*[\s\S]*?Fan\s*2\s*[:=]?\s*[1-9]\d*";
        private const string FanZero = @"Fan\s*1\s*[:=]?\s*0\b[\s\S]*?Fan\s*2\s*[:=]?\s*0\b";

        public static TestProcedure Build()
        {
            var b = new ProcedureBuilder(Name, "810-231016-007",
                "TPI 510-231016-007 rev B (Draft V5)",
                "PCBA,INTFC,CTRL,VORTEX,XY5+ – functional test, TPI steps 34–148 (without PSoC/FPGA programming, steps 1–33, and the high voltage test 9.9). " +
                "+24 V / 5 A from the OWON SP6101 to J7. COM commands to the UUT are typed into Termite automatically.");

            Versions(b);
            Sec92(b);
            Sec93(b);
            Sec94(b);
            Sec95(b);
            Sec96(b);
            Sec97(b);
            Sec98(b);
            return b.Procedure;
        }

        // ------------------------------------------------------------------ 9.1.3
        private static void Versions(ProcedureBuilder b)
        {
            b.Section("9.1.3", "Testing U39, U33 Hardware and Robot Versions");

            b.Step("34", "Connect P10, P12 & P17 using adapter cable to J10, J12 & J17, respectively.")
                .Note("This procedure starts at step 34: the PSoC and the FPGA of the board are already programmed (TPI steps 1–33). " +
                      "The program switches the power supply output OFF before the cables are connected; step 36 sets 24 V / 5 A and switches it ON.")
                .PsuOff()
                .Check("ESD wrist strap on and grounded",
                       "OWON power cable (+24 V) connected to J7, correct polarity",
                       "RS232-USB cable connected to the PC",
                       "P10 → J10", "P12 → J12 (with RS232 cable: pins 48, 49, 50)", "P17 → J17");
            b.Step("35", "Close switch S24.")
                .Check("S24 ON (closed)");
            b.Step("36", "Turn ON +24VDC power supply.")
                .PsuOn();
            b.Step("37–38", "Serial port settings: COMx (serial cable connected to pins 48 and 49 of J12), 19200 N-8-1.")
                .Info("The program opens Termite with these settings in the next step, types the command and reads the reply. The COM port is selected in Settings (Admin).");
            b.Step("39–40", "Type GET_BOARD_VERSION and press enter. The correct response is shown in Figure 16 (hardware version 7).")
                .Note("No reply: check the COM port, the RS232 cable on P12 (pins 48/49/50), S24 is ON, SW1/SW2.")
                .Uut("GET_BOARD_VERSION", @"VERSION\s*[:=]?\s*7\b", "VERSION = 7", SimBoardVersion)
                .StopOnFail();
            b.Step("41–42", "Type RQ_VERSION and press enter. The correct response is shown in Figure 17 (Robot version 2.00).")
                .Uut("RQ_VERSION", @"VERSION\s*[:=]?\s*2\.00", "Robot uC VERSION 2.00", SimRobotVersion)
                .StopOnFail();
            b.Step("43", "Set the switches SW1 and SW2 to RUN position.")
                .Check("SW1 in RUN position", "SW2 in RUN position");
            b.Step("44", "Turn OFF switch S24.")
                .Check("S24 OFF");
            b.Step("45", "Turn OFF the +24VDC power and disconnect all cables from UUT.")
                .PsuOff()
                .Check("All cables disconnected from the UUT");
        }

        // ------------------------------------------------------------------ 9.2
        private static void Sec92(ProcedureBuilder b)
        {
            b.Section("9.2", "Testing U41 to U45, U57, K12 relay");

            b.Step("45A", "Setup before step 46 (not in TPI – from hand-over document).")
                .Note("TPI step 45 removes all cables, but step 46 uses SA/SB on the plugs: connect the 3 plugs and the power cable to J7 again (step 47 switches the power ON). All 3 plugs stay connected until step 148. Do NOT remove P17 in between (+24V_TOOL is only supplied through P17).")
                .Checklist("Preparation",
                    "Connect P10 → J10, P12 → J12, P17 → J17 again",
                    "Connect the OWON power cable (+24 V) to J7 again, correct polarity",
                    "All switches on the plugs OFF, SB in P3",
                    "Flying wires INTLK (P17) and VAC (P12) insulated, not clipped",
                    "SW1, SW2 in RUN position");
            b.Step("46", "Turn switch SA into the OFF position and turn switch SB to the P3 (24V) position on the fixture.")
                .Check("SA OFF", "SB in P3 (24V)");
            b.Step("47", "Turn ON the Power Supply.")
                .PsuOn();
            b.Step("48", "Check LED DS27 turns ON Yellow.")
                .Note("DS27 in this section is the LED on the BOARD.")
                .State("OFF,YELLOW,GREEN", "DS27 (board)=YELLOW");
            b.Step("49", "Check the continuity between Pin# 21 and Pin# 25 of J12 connector, it should be OPEN.")
                .Note("Measure on the 2 pins of switch SA on P12 (pin 1 = J12 pin 21, pin 2 = J12 pin 25). Continuity range.")
                .State("OPEN,SHORT", "J12 pin 21 – pin 25=OPEN");
            b.Step("50", "Turn switch SB to the P1 (0V) position and turn ON switch SA.")
                .Check("SB in P1 (0V)", "SA ON");
            b.Step("51", "Check LED DS27 turns ON Green.")
                .State("OFF,YELLOW,GREEN", "DS27 (board)=GREEN");
            b.Step("52", "Check the continuity between Pin# 21 and Pin# 25 of J12 connector, it should be SHORT.")
                .State("OPEN,SHORT", "J12 pin 21 – pin 25=SHORT");
            b.Step("53", "Turn switch SB back to the P3 (24V) position and turn OFF switch SA.")
                .Check("SB in P3 (24V)", "SA OFF");
            b.Step("54", "Switch S19 – S22 are in the ON position and DS3, DS4, DS9, DS10 are ON.")
                .Note("S19–S22 are on P17. DS3–DS14 are LEDs on P12.")
                .Check("S19, S20, S21, S22 ON")
                .Leds("ON", "DS3 (P12)", "DS4 (P12)", "DS9 (P12)", "DS10 (P12)");
            b.Step("55", "Turn switch S23 ON and DS5 – DS8 and DS11 – DS14 are on.")
                .Check("S23 ON")
                .Leds("ON", "DS5 (P12)", "DS6 (P12)", "DS7 (P12)", "DS8 (P12)", "DS11 (P12)", "DS12 (P12)", "DS13 (P12)", "DS14 (P12)");
            b.Step("56", "Turn switch SA into the ON position.")
                .Check("SA ON");
            b.Step("57", "Check LED DS3 - DS12 turns OFF.")
                .Note("The TPI lists DS3–DS12 only; DS13 and DS14 are recorded here as well.")
                .Leds("OFF", "DS3 (P12)", "DS4 (P12)", "DS5 (P12)", "DS6 (P12)", "DS7 (P12)", "DS8 (P12)",
                      "DS9 (P12)", "DS10 (P12)", "DS11 (P12)", "DS12 (P12)", "DS13 (P12)", "DS14 (P12)");
            b.Step("58", "Turn OFF switch SA and the Power Supply.")
                .Check("SA OFF")
                .PsuOff();
        }

        // ------------------------------------------------------------------ 9.3
        private static void Sec93(ProcedureBuilder b)
        {
            b.Section("9.3", "Testing U7 to U17 and K13 relay");

            var leds = new List<string>();
            for (int i = 17; i <= 28; i++) leds.Add("DS" + i + " (P17)");

            b.Step("59", "Turn ON switch SE.")
                .Check("SE ON");
            b.Step("60", "Short Pin# 16, 18 to Pin# 15 of J13 connector.")
                .Check("J13 pin 16 and pin 18 connected to pin 15");
            b.Step("61", "Turn ON the power supply.")
                .PsuOn();
            b.Step("62", "Check LED DS17 to DS 28 turns ON.")
                .Note("DS17–DS28 in this section are the LEDs on P17.")
                .Leds("ON", leds.ToArray());
            b.Step("63", "Turn ON switch SA.")
                .Check("SA ON");
            b.Step("64", "Check LED DS17 to DS 28 turns OFF.")
                .Leds("OFF", leds.ToArray());
            b.Step("65", "Turn OFF the power supply.")
                .PsuOff();
            b.Step("66", "Remove the short from Pin# 16, 18 and Pin# 15 of J13 connector.")
                .Check("Short J13 pin 16, 18 – pin 15 removed");
            b.Step("67", "Turn OFF switch SE and SA.")
                .Check("SE OFF", "SA OFF");
            b.Step("68", "Turn ON the Power Supply.")
                .Warn("BEFORE THE FPGA TEST (U32 has been blown in section 9.4 before): no jumper on J13, J14, J16; no flying wire clipped; no probe touching the board.")
                .Checklist("Check before section 9.4",
                    "No jumper on J13, J14, J16",
                    "Flying wires INTLK and VAC insulated, not clipped",
                    "S1–S23 on P17 all OFF",
                    "SA OFF, SB in P3")
                .PsuOn();
        }

        // ------------------------------------------------------------------ 9.4
        private static string AddressSwitches(int address)
        {
            var parts = new List<string>();
            for (int bit = 5; bit >= 0; bit--)
                parts.Add("A" + bit + " " + (((address >> bit) & 1) == 1 ? "OFF" : "ON"));
            return string.Join("   ", parts);
        }

        private static void Sec94(ProcedureBuilder b)
        {
            b.Section("9.4", "FPGA logic test (U46–U56, U27)");

            b.Step("69–74", "Follow the table for the switch combination to test the FPGA. The latch switch AL needs to be toggled for the address bus to be latched in the FPGA. A0 - A5 is the address selection switch. Output can be visualized on OUT1 and OUT2. Change switch SB position to P3 for 24V and to P1 for GND.")
                .Info("Address switches A0–A5 on P10: ON = bit 0, OFF = bit 1.\r\n" +
                      "Latch the address: toggle AL  OFF → ON → OFF.\r\n" +
                      "OUT1 and OUT2 are the 2 LEDs on P10.  SA is on P12.  SB and S1–S23 are on P17.\r\n" +
                      "SW-Dn in the TPI = switch Sn on P17 (J17 pin n) – waiting for confirmation by the customer.\r\n" +
                      "Each test case is one step: set the address, latch AL, then do line by line and select the OUT1/OUT2 state that you see.");

            // Case 1–21: 1 switch dữ liệu
            for (int n = 1; n <= 21; n++)
            {
                string d = "SW-D" + n;
                b.Step("74 · case " + n, "FPGA logic test case " + n + ": address " + n + ", data switch " + d + ".")
                    .Checklist("Set address " + n,
                        "P10: " + AddressSwitches(n),
                        "Toggle AL: OFF → ON → OFF",
                        "All other SW-D switches (S1–S23 on P17) OFF")
                    .StateTitled("OUT1 / OUT2 on P10", "ON,OFF",
                        "SA OFF · SB P3 · " + d + " ON >> OUT1=OFF, OUT2=OFF",
                        "SA OFF · SB P3 · " + d + " OFF >> OUT1=ON, OUT2=ON",
                        "SA ON · SB P1 · " + d + " ON >> OUT1=OFF, OUT2=OFF",
                        "SA ON · SB P1 · " + d + " OFF >> OUT1=ON, OUT2=ON");
            }

            // Case 22–33: cặp switch (XOR), SA OFF, SB P3
            int[,] pairs =
            {
                { 22, 24, 2, 3 }, { 23, 25, 5, 6 }, { 24, 26, 9, 10 }, { 25, 27, 11, 12 },
                { 26, 28, 1, 2 }, { 27, 29, 3, 4 }, { 28, 30, 7, 8 }, { 29, 31, 10, 11 },
                { 30, 32, 13, 14 }, { 31, 33, 15, 16 }, { 32, 34, 17, 18 }, { 33, 35, 19, 20 }
            };
            for (int k = 0; k < pairs.GetLength(0); k++)
            {
                int tc = pairs[k, 0];
                int addr = pairs[k, 1];
                string a = "SW-D" + pairs[k, 2];
                string c = "SW-D" + pairs[k, 3];
                b.Step("74 · case " + tc, "FPGA logic test case " + tc + ": address " + addr + ", data switches " + a + " & " + c + ".")
                    .Checklist("Set address " + addr,
                        "P10: " + AddressSwitches(addr),
                        "Toggle AL: OFF → ON → OFF",
                        "SA OFF, SB in P3",
                        "All other SW-D switches OFF")
                    .StateTitled("OUT1 / OUT2 on P10", "ON,OFF",
                        a + " OFF & " + c + " OFF >> OUT1=OFF, OUT2=OFF",
                        a + " ON & " + c + " OFF >> OUT1=ON, OUT2=ON",
                        a + " ON & " + c + " ON >> OUT1=OFF, OUT2=OFF",
                        a + " OFF & " + c + " ON >> OUT1=ON, OUT2=ON",
                        a + " OFF & " + c + " OFF >> OUT1=OFF, OUT2=OFF");
            }

            // Bước 75: Mapper
            string mapperNote = "The TPI result sheet says address 22 = MAPPER A, 23 = MAPPER B (the opposite of the table in step 75). Follow the table of step 75 and record which switch really changes OUT.";
            b.Step("75 · mapper 1", "Mapper test case 1: address 22, SW MAPPER B.")
                .Note(mapperNote)
                .Checklist("Set address 22", "P10: " + AddressSwitches(22), "Toggle AL: OFF → ON → OFF")
                .StateTitled("OUT1 / OUT2 on P10", "ON,OFF",
                    "MAPPER_B ON >> OUT1=OFF, OUT2=OFF",
                    "MAPPER_B OFF >> OUT1=ON, OUT2=ON")
                .State("MAPPER_A,MAPPER_B,NO CHANGE", "Switch that really changes OUT=");
            b.Step("75 · mapper 2", "Mapper test case 2: address 23, SW MAPPER A.")
                .Note(mapperNote)
                .Checklist("Set address 23", "P10: " + AddressSwitches(23), "Toggle AL: OFF → ON → OFF")
                .StateTitled("OUT1 / OUT2 on P10", "ON,OFF",
                    "MAPPER_A ON >> OUT1=OFF, OUT2=OFF",
                    "MAPPER_A OFF >> OUT1=ON, OUT2=ON")
                .State("MAPPER_A,MAPPER_B,NO CHANGE", "Switch that really changes OUT=");

            b.Step("76", "After validation of the FPGA logic, bring back switch position A0 to A5, SA to OFF position and SB to P3 position then power cycle the UUT.")
                .Check("A0–A5 back in the initial position (ON)", "MAPPER_A, MAPPER_B, AL OFF", "S1–S23 OFF", "SA OFF, SB in P3")
                .PsuCycle(3000);

            const string hint = "Meter in the DC V range (NOT in a current range). Place the probes carefully: touching the +24V pin (J13 pin 1) by mistake can destroy U32. P10 must be connected.";
            string[,] volts =
            {
                { "77", "J13", "5", "14" }, { "78", "J13", "6", "14" }, { "79", "J13", "11", "14" }, { "80", "J13", "12", "14" },
                { "81", "J14", "5", "14" }, { "82", "J14", "6", "14" }, { "83", "J14", "11", "14" }, { "84", "J14", "12", "14" },
                { "85", "J16", "5", "8" }, { "86", "J16", "6", "8" }
            };
            for (int k = 0; k < volts.GetLength(0); k++)
            {
                string con = volts[k, 1], pin = volts[k, 2], refPin = volts[k, 3];
                b.Step(volts[k, 0], "Check the voltage at Pin# " + pin + " with ref to Pin# " + refPin + " of " + con + " connector, it should be 20 to 24VDC.")
                    .Measure(con + " pin " + pin + " to pin " + refPin, 20, 24, "V", hint);
            }
        }

        // ------------------------------------------------------------------ 9.5
        private static void Sec95(ProcedureBuilder b)
        {
            b.Section("9.5", "K1, K2, K3 and K23 relay testing");

            b.Step("87", "Short Pin# 24 to Pin# 25 of J17 connector.")
                .Note("Plug P17 is connected: use the FLYING WIRE INTLK (soldered to P17 pin 24) and clip it to SB pin 3 (+24V).")
                .Check("Flying wire INTLK clipped to SB pin 3");
            b.Step("88", "Turn ON the Power supply.")
                .PsuOn();
            b.Step("89", "Measure the resistance between Pin#1 of J1 connector and Pin# 1 of J3 connector, it should be zero ohms.")
                .Measure("J1 pin 1 – J3 pin 1", 0, 1, "Ω");
            b.Step("90", "Measure the resistance between Pin# 2 of J1 connector and Pin# 2 of J3 connector, it should be zero ohms.")
                .Measure("J1 pin 2 – J3 pin 2", 0, 1, "Ω");
            b.Step("91", "Check LEDs DS1 turn ON.")
                .Leds("ON", "DS1 (board)");
            b.Step("92", "Remove the short between Pin# 24 and Pin# 25 of J17 connector.")
                .Check("Flying wire INTLK removed (wire end insulated)");
            b.Step("93", "Measure the resistance between Pin#1 of J1 connector and Pin# 1 of J3 connector, it should be OPEN.")
                .State("OPEN,SHORT", "J1 pin 1 – J3 pin 1=OPEN");
            b.Step("94", "Measure the resistance between Pin# 2 of J1 connector and Pin# 2 of J3 connector, it should be OPEN.")
                .State("OPEN,SHORT", "J1 pin 2 – J3 pin 2=OPEN");
            b.Step("95", "Check LEDs DS1 turns OFF.")
                .Leds("OFF", "DS1 (board)");
            b.Step("96", "Short Pin# 24 to Pin# 25 of J17 connector.")
                .Check("Flying wire INTLK clipped to SB pin 3 again (keep it clipped until the end of section 9.6)");
        }

        // ------------------------------------------------------------------ 9.6
        private static void Sec96(ProcedureBuilder b)
        {
            b.Section("9.6", "K4, K6, K8, K9, K10, K11, K14, K15, K16, K17 relay testing");

            b.Step("97", "Measure the resistance between Pin# 5 of J3 connector and Pin# 1 of J21 connector it should be 100K Ohms.")
                .Measure("J3 pin 5 – J21 pin 1", 95, 105, "kΩ", "Enter the value in kΩ.");
            b.Step("98", "Turn OFF the power supply.")
                .PsuOff();
            b.Step("99", "Measure the resistance between Pin# 5 of J3 connector and Pin# 1 of J21 connector it should be OPEN.")
                .State("OPEN,SHORT", "J3 pin 5 – J21 pin 1=OPEN");
            b.Step("100", "Turn ON the power supply.")
                .PsuOn();
            b.Step("101", "Check LED DS5, DS6, DS28 and DS29 are in OFF condition.")
                .Note("DS5, DS6, DS28, DS29 in this section are the LEDs on the BOARD.")
                .Leds("OFF", "DS5 (board)", "DS6 (board)", "DS28 (board)", "DS29 (board)");
            b.Step("102", "Short Pin# 23 to Pin# 22 of J13 connector.")
                .Check("J13 pin 23 – pin 22 connected");
            b.Step("103", "Check LED DS5, DS6 turns ON.")
                .Leds("ON", "DS5 (board)", "DS6 (board)");
            b.Step("104", "Short Pin# 25 to Pin# 24 of J13 connector.")
                .Check("J13 pin 25 – pin 24 connected");
            b.Step("105", "Check LED DS28, DS29 turns ON.")
                .Leds("ON", "DS28 (board)", "DS29 (board)");
            b.Step("106", "Measure the resistance between Pin# 5 of J4 connector and Pin# 1 of J6 connector it should be Zero ohms.")
                .Measure("J4 pin 5 – J6 pin 1", 0, 1, "Ω");
            b.Step("107", "Turn OFF the power supply.")
                .PsuOff();
            b.Step("108", "Measure the resistance between Pin# 5 of J4 connector and Pin# 1 of J6 connector it should be OPEN.")
                .State("OPEN,SHORT", "J4 pin 5 – J6 pin 1=OPEN");
            b.Step("109", "Connect Pin# 24 to Pin# 25 of J17 for energizing K8 relay.")
                .Check("Flying wire INTLK is still clipped to SB pin 3");
            b.Step("110", "Turn ON the Power supply.")
                .PsuOn();
            b.Step("111", "Check the LED DS13 glows.")
                .Leds("ON", "DS13 (board)");
            b.Step("112", "Measure the resistance between Pin# 2 and Pin# 26 of J10 connector it should be Zero ohms.")
                .Measure("J10 pin 2 – pin 26", 0, 1, "Ω", "Measure at the solder cup of pin 2 of P10 (P10 is connected).");
            b.Step("113", "Connect Pin# 16 of J14 to Pin# 17 (GND) of J14 for energizing K9 relay.")
                .Check("J14 pin 16 – pin 17 (GND) connected");
            b.Step("114", "Check LED DS14 glows.")
                .Leds("ON", "DS14 (board)");
            b.Step("115", "Check the voltage at Pin# 1 of J15 connector with respect to GND it should be 24V.")
                .Measure("J15 pin 1 to GND", 23, 24, "V");
            b.Step("116", "Disconnect Pin# 16 of J14 from Pin# 17 (GND) of J14.")
                .Check("Wire J14 pin 16 – pin 17 removed");
            b.Step("117", "Check the voltage at Pin# 1 of J15 connector with respect to GND it should be 0V.")
                .Measure("J15 pin 1 to GND", 0, 1, "V");
            b.Step("118", "Connect Pin# 12, 36 to Pin# 25 of J12 connector energizing K10 and K11 relay.")
                .Note("Plug P12 is connected: use the FLYING WIRE VAC (soldered to P12 pins 12 + 36) and clip it to SA pin 2 (GND).")
                .Check("Flying wire VAC clipped to SA pin 2");
            b.Step("119", "Check LED DS15, DS16 turns ON.")
                .Leds("ON", "DS15 (board)", "DS16 (board)");
            b.Step("120", "Measure the Voltage at Pin# 8 of J20 with respect to GND, it should be around 24V.")
                .Measure("J20 pin 8 to GND", 23, 24, "V");
            b.Step("121", "Measure the Voltage at Pin# 5 of J20 with respect to GND, it should be around 24V.")
                .Note("The TPI result sheet says \"Pin# 4, 5 of J20\".")
                .Measure("J20 pin 5 to GND", 23, 24, "V");
            b.Step("122", "Disconnect Pin# 12, 36 from Pin# 25 of J12 connector.")
                .Check("Flying wire VAC removed (wire end insulated)");
            b.Step("123", "Measure the Voltage at Pin# 8 of J20 with respect to GND, it should be around 0V.")
                .Measure("J20 pin 8 to GND", 0, 1, "V");
            b.Step("124", "Measure the Voltage at Pin# 5 of J20 with respect to GND, it should be around 0V.")
                .Measure("J20 pin 5 to GND", 0, 1, "V");
            b.Step("125", "Turn OFF the power supply.")
                .PsuOff();
        }

        // ------------------------------------------------------------------ 9.7
        private static void Sec97(ProcedureBuilder b)
        {
            b.Section("9.7", "Testing U28 and U29");

            const string ledHint = "4.7 kΩ resistor in series with an external LED (no plug). LED anode towards ";
            b.Step("126", "Connect Pin# 9 and 4 to Pin# 6 of J19 connector.")
                .Check("J19 pin 9 and pin 4 connected to pin 6");
            b.Step("127", "Connect the resistor and LED to Pin# 1 of J13 connector and Pin# 3 of J13 connector as shown in figure.")
                .Note(ledHint + "J13 pin 1.")
                .Check("R + LED connected between J13 pin 1 and J13 pin 3");
            b.Step("128", "Turn ON the power supply.")
                .PsuOn();
            b.Step("129", "Check the LED glows.")
                .Leds("ON", "External LED");
            b.Step("130", "Connect resistor and LED to Pin# 1 of J13 connector and to Pin# 4 of J13 connector as shown in figure.")
                .Check("R + LED moved to J13 pin 1 and J13 pin 4");
            b.Step("131", "Check the Led glows.")
                .Leds("ON", "External LED");
            b.Step("132", "Turn OFF the power supply.")
                .PsuOff();
            b.Step("133", "Connect Pin# 20 to Pin# 21 of J13 connector.")
                .Check("J13 pin 20 – pin 21 connected");
            b.Step("134", "Connect the resistor and LED to Pin# 10 of J19 connector and Pin# 1 of J20 connector, check the LED glows.")
                .Note(ledHint + "J20 pin 1. The TPI does not say to switch the power ON in this step: the program switches it ON after the LED is connected.")
                .Check("R + LED connected between J19 pin 10 and J20 pin 1")
                .PsuOn()
                .Leds("ON", "External LED");
            b.Step("135", "Disconnect the resistor LED combination from the UUT connectors.")
                .Check("R + LED removed", "Wires on J19 (pins 9, 4 – 6) and J13 (pins 20 – 21) removed");
        }

        // ------------------------------------------------------------------ 9.8
        private static void Sec98(ProcedureBuilder b)
        {
            b.Section("9.8", "Fan Test");

            b.Step("136", "Connect Fan test assembly 853-234842-003 to J9 and J29 connector.")
                .Check("Fan test assembly 853-234842-003 connected to J9 and J29");
            b.Step("137", "Verify fans are spinning.")
                .State("SPINNING,STOPPED", "FAN1=SPINNING", "FAN2=SPINNING");
            b.Step("138", "Close switch S24.")
                .Check("S24 ON (closed)");
            b.Step("139–142", "Type GET_FAN_RPM and press enter. Fan 1 and Fan 2 speed should be nonzero.")
                .Uut("GET_FAN_RPM", FanNonZero, "Fan 1 > 0 and Fan 2 > 0", SimFanOn);
            b.Step("143", "Remove Fan test assembly 853-234842-003 from J9 and J29 connector.")
                .Check("Fan test assembly removed from J9 and J29");
            b.Step("144–145", "Type GET_FAN_RPM and press enter. Fan 1 and Fan 2 speed should be zero.")
                .Uut("GET_FAN_RPM", FanZero, "Fan 1 = 0 and Fan 2 = 0", SimFanOff);
            b.Step("146", "Note down the readings and observations in the results column.")
                .Info("The program has already recorded the results in the test log.");
            b.Step("147", "Turn off the DC power supply.")
                .PsuOff();
            b.Step("148", "Remove all the connections from UUT.")
                .Check("P10, P12, P17 removed", "Power cable J7 and RS232 cable removed", "S24 OFF");
        }
    }
}
