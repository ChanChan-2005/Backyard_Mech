param([string]$BaseUrl='http://127.0.0.1:5099',[string]$ConnectionString='',[string]$Login='admin123',[string]$Password='admin123')
$ErrorActionPreference='Stop'
if (-not $ConnectionString) {
    $projectRoot=Split-Path $PSScriptRoot -Parent
    $localSettings=Join-Path $projectRoot 'appsettings.Local.json'
    $settingsPath=if(Test-Path $localSettings){$localSettings}else{Join-Path $projectRoot 'appsettings.json'}
    $ConnectionString=(Get-Content $settingsPath -Raw | ConvertFrom-Json).ConnectionStrings.DefaultConnection
}
$db=New-Object System.Data.SqlClient.SqlConnection $ConnectionString
$db.Open()
function Sql($query){$cmd=$db.CreateCommand();$cmd.CommandText=$query;try{$cmd.ExecuteScalar()}finally{$cmd.Dispose()}}
function Check($ok,$message){if(!$ok){throw "FAIL: $message"};Write-Output "PASS: $message"}
function Token($html){[regex]::Match($html,'name="__RequestVerificationToken" type="hidden" value="([^"]+)"').Groups[1].Value}
$session=New-Object Microsoft.PowerShell.Commands.WebRequestSession
function GetPage($path){Invoke-WebRequest "$BaseUrl$path" -WebSession $session -UseBasicParsing}
function Post($action,$body){$body['__RequestVerificationToken']=Token (GetPage '/Owner/Appointments').Content;Invoke-WebRequest "$BaseUrl/Owner/$action" -Method Post -Body $body -WebSession $session -UseBasicParsing}
function Stamp($path,$dialog){$html=(GetPage $path).Content;[regex]::Match($html,"(?s)id=`"$dialog`".*?name=`"Expected`" value=`"([^`"]+)`"").Groups[1].Value}
function AStamp($id){Stamp '/Owner/Appointments' "appointment-edit-$id"}
function VStamp{Stamp "/Owner/VehicleHistory/$vehicle" 'transfer-owner'}
$mark='IntakeSmoke-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$suffix=([Guid]::NewGuid().ToString('N') -replace '[^0-9]','').PadRight(6,'0').Substring(0,6)
$vinChars=('1HGCM82603A'+$suffix).ToCharArray()
$vinValues=@{A=1;B=2;C=3;D=4;E=5;F=6;G=7;H=8;J=1;K=2;L=3;M=4;N=5;P=7;R=9;S=2;T=3;U=4;V=5;W=6;X=7;Y=8;Z=9}
$weights=@(8,7,6,5,4,3,2,10,0,9,8,7,6,5,4,3,2)
$sum=0; for($i=0;$i -lt 17;$i++){ $number=0; if([int]::TryParse([string]$vinChars[$i],[ref]$number)){$sum+=$number*$weights[$i]}else{$sum+=$vinValues[[string]$vinChars[$i]]*$weights[$i]} }
$check=$sum%11; $vinChars[8]=if($check -eq 10){'X'}else{[char]([int][char]'0'+$check)}
$vin=-join $vinChars
$plate=[Guid]::NewGuid().ToString('N').Substring(0,8).ToUpperInvariant()
$owner=$customer=$next=$vehicle=$service=$second=$staff=$reader=0
try {
    $owner=[int](Sql "INSERT Users(Email,UserName,PasswordHash,Role,IsActive,CreatedAt) SELECT N'$mark',N'$mark',PasswordHash,N'Owner',1,GETUTCDATE() FROM Users WHERE Email=N'$Login'; SELECT CAST(SCOPE_IDENTITY() AS int);")
    $page=GetPage '/Account/Login'
    $null=Invoke-WebRequest "$BaseUrl/Account/Login" -Method Post -Body @{Email=$mark;Password=$Password;__RequestVerificationToken=(Token $page.Content)} -WebSession $session -UseBasicParsing
    Check ((GetPage '/Owner/VehicleHistory').Content.Contains('register-vehicle')) 'Vehicle registry and registration modal render'
    Check ((GetPage '/Owner/Appointments').Content.Contains('data-calendar-mode')) 'Appointment calendar and modals render'
    $customer=[int](Sql "INSERT Customer(FirstName,MiddleName,LastName,CreatedUtc,IsActive,IsArchived,IsDeleted) VALUES(N'$mark',N'Middle',N'First',GETUTCDATE(),1,0,0); SELECT CAST(SCOPE_IDENTITY() AS int);")
    $next=[int](Sql "INSERT Customer(FirstName,LastName,CreatedUtc,IsActive,IsArchived,IsDeleted) VALUES(N'$mark',N'Second',GETUTCDATE(),1,0,0); SELECT CAST(SCOPE_IDENTITY() AS int);")
    $service=[int](Sql "INSERT Service(ServiceName,IsActive) VALUES(N'$mark-one',1); SELECT CAST(SCOPE_IDENTITY() AS int);")
    $second=[int](Sql "INSERT Service(ServiceName,IsActive) VALUES(N'$mark-two',1); SELECT CAST(SCOPE_IDENTITY() AS int);")
    $staff=[int](Sql "INSERT EmployeeProfile(FirstName,LastName,JobTitle,IsActive,IsArchived,IsDeleted) VALUES(N'$mark',N'Tech',N'Technician',1,0,0); SELECT CAST(SCOPE_IDENTITY() AS int);")
    $vform=@{CustomerId=$customer;Make='Test';Model='Intake';Year=2024;VIN=$vin;LicensePlate=$plate;Odometer=100}
    $null=Post 'AddVehicle' $vform
    $vehicle=[int](Sql "SELECT VehicleId FROM Vehicle WHERE VIN=N'$vin'")
    Check ($vehicle -gt 0) 'Vehicle registration saved'
    $selectedPage=(GetPage "/Owner/VehicleHistory?customerId=$customer").Content
    Check ($selectedPage -match "value=`"$customer`" selected=`"selected`"") 'Filtered customer is preselected in Add Vehicle'
    Check ((Sql "SELECT COUNT(*) FROM VehicleOdometerHistory WHERE VehicleId=$vehicle") -eq 1) 'Initial odometer recorded in history'
    Check ((Sql "SELECT OwnerMiddleName FROM VehicleOwnership WHERE VehicleId=$vehicle") -eq 'Middle') 'Owner name snapshot includes middle name'
    $null=Post 'AddVehicle' $vform
    Check ((Sql "SELECT COUNT(*) FROM Vehicle WHERE VIN=N'$vin'") -eq 1) 'Duplicate VIN rejected'
    $invalid=$vform.Clone();$invalid.VIN='INVALID';$invalid.Year='02024';$invalid.Make='X'*51
    $null=Post 'AddVehicle' $invalid
    Check ((Sql "SELECT COUNT(*) FROM Vehicle WHERE VehicleId=$vehicle") -eq 1 -and (Sql "SELECT COUNT(*) FROM Vehicle WHERE VIN=N'INVALID'") -eq 0) 'Invalid year, VIN and excessive make rejected by server'
    $invalidOwner=$vform.Clone();$invalidOwner.CustomerId=99999999
    $null=Post 'AddVehicle' $invalidOwner
    Check ((Sql "SELECT COUNT(*) FROM Vehicle WHERE VIN=N'$vin'") -eq 1) 'Unknown owner ID rejected by server'
    $edit=@{VehicleId=$vehicle;Expected=(VStamp);Make='X'*51;Model='Intake';Year='02024';Color='Blue2';VIN=$vin;LicensePlate=$plate}
    $null=Post 'UpdateVehicle' $edit
    Check ((Sql "SELECT Make FROM Vehicle WHERE VehicleId=$vehicle") -eq 'Test') 'Invalid edit rejected by server'
    $edit.Make='Tested';$edit.Year='2024';$edit.Color='Deep Blue'
    $null=Post 'UpdateVehicle' $edit
    Check ((Sql "SELECT Make FROM Vehicle WHERE VehicleId=$vehicle") -eq 'Tested') 'Valid edit saved'
    $stamp=VStamp
    $null=Post 'RecordVehicleOdometer' @{VehicleId=$vehicle;Expected=$stamp;Odometer=99}
    Check ((Sql "SELECT Odometer FROM Vehicle WHERE VehicleId=$vehicle") -eq 100) 'Decreasing mileage rejected'
    $null=Post 'RecordVehicleOdometer' @{VehicleId=$vehicle;Expected=$stamp;Odometer=110}
    $null=Post 'RecordVehicleOdometer' @{VehicleId=$vehicle;Expected=$stamp;Odometer=120}
    Check ((Sql "SELECT Odometer FROM Vehicle WHERE VehicleId=$vehicle") -eq 110) 'Stale odometer write rejected'
    $stamp=VStamp
    $null=Post 'RecordVehicleOdometer' @{VehicleId=$vehicle;Expected=$stamp;Odometer=110}
    $null=Post 'RecordVehicleOdometer' @{VehicleId=$vehicle;Expected=$stamp;Odometer=110}
    Check ((Sql "SELECT COUNT(*) FROM VehicleOdometerHistory WHERE VehicleId=$vehicle") -eq 3) 'Same-reading replay cannot duplicate odometer history'
    $stamp=VStamp
    $null=Post 'RecordVehicleOdometer' @{VehicleId=$vehicle;Expected=$stamp;Odometer=100;AuthorityVerified='true';CorrectionReason='Verified prior entry mistake'}
    Check ((Sql "SELECT Odometer FROM Vehicle WHERE VehicleId=$vehicle") -eq 100 -and (Sql "SELECT COUNT(*) FROM VehicleOdometerHistory WHERE VehicleId=$vehicle AND IsCorrection=1") -eq 1) 'Authorized odometer correction preserves history'
    $transfer=@{VehicleId=$vehicle;Expected=(VStamp);CustomerId=$next;Reason='Verified sale';AuthorityVerified='false'}
    $null=Post 'TransferVehicleOwnership' $transfer
    Check ((Sql "SELECT COUNT(*) FROM VehicleOwnership WHERE VehicleId=$vehicle") -eq 1) 'Ownership transfer requires authority verification'
    $transfer.AuthorityVerified='true';$null=Post 'TransferVehicleOwnership' $transfer
    Check ((Sql "SELECT COUNT(*) FROM VehicleOwnership WHERE VehicleId=$vehicle") -eq 2) 'Transfer appends ownership history'
    Check ((Sql "SELECT COUNT(*) FROM VehicleOwnership WHERE VehicleId=$vehicle AND OwnershipEndUtc IS NULL AND CustomerId=$next") -eq 1) 'Exactly one current owner after transfer'
    Check ((Sql "SELECT OwnerLastName FROM VehicleOwnership WHERE VehicleId=$vehicle AND CustomerId=$customer") -eq 'First') 'Previous owner snapshot retained'

    $form=@{CustomerId=$customer;VehicleId=$vehicle;ScheduledDate='2036-02-04';StartTime='09:00';EndTime='10:00';'ServiceIds[0]'=$service;'ServiceIds[1]'=$second;Notes=$mark;AppointmentStatus='Completed';AppointmentType='Forged';ViewMode='list'}
    $null=Post 'CreateAppointment' $form
    Check ((Sql "SELECT COUNT(*) FROM Appointment WHERE VehicleId=$vehicle") -eq 0) 'Former owner cannot book transferred vehicle'
    $form.CustomerId=$next;$null=Post 'CreateAppointment' $form
    $appointment=[int](Sql "SELECT AppointmentId FROM Appointment WHERE VehicleId=$vehicle")
    Check ($appointment -gt 0) 'Current owner can create appointment'
    Check ((Sql "SELECT AppointmentStatus FROM Appointment WHERE AppointmentId=$appointment") -eq 'Scheduled') 'Client cannot forge advanced status'
    Check ((Sql "SELECT AppointmentType FROM Appointment WHERE AppointmentId=$appointment") -eq 'Scheduled') 'Appointment type stores entry path rather than service name'
    Check ((Sql "SELECT COUNT(*) FROM AppointmentService WHERE AppointmentId=$appointment AND ServiceId IN ($service,$second)") -eq 2) 'Multiple requested services linked and snapshotted'
    Check ([DBNull]::Value.Equals((Sql "SELECT PreferredMechanicName FROM Appointment WHERE AppointmentId=$appointment"))) 'Preferred mechanic is no longer stored separately'
    Check ([DBNull]::Value.Equals((Sql "SELECT AssignedMechanicName FROM Appointment WHERE AppointmentId=$appointment"))) 'Unassigned appointment remains unassigned'
    $null=Post 'CreateAppointment' $form
    Check ((Sql "SELECT COUNT(*) FROM Appointment WHERE VehicleId=$vehicle") -eq 1) 'Overlapping vehicle booking rejected'
    $transfer.Expected=VStamp;$transfer.CustomerId=$customer;$null=Post 'TransferVehicleOwnership' $transfer
    Check ((Sql "SELECT COUNT(*) FROM VehicleOwnership WHERE VehicleId=$vehicle") -eq 2) 'Open appointment blocks ownership transfer'
    $form.AppointmentId=$appointment;$form.Expected=AStamp $appointment;$form.AssignedEmployeeProfileId=$staff
    $null=Post 'EditAppointment' $form
    Check ([DBNull]::Value.Equals((Sql "SELECT AssignedMechanicName FROM Appointment WHERE AppointmentId=$appointment"))) 'Assignment outside staff availability rejected'
    $form.Remove('AssignedEmployeeProfileId');$form.StartTime='11:00';$form.EndTime='12:00';$form.Notes='Edited';$null=Post 'EditAppointment' $form
    Check ((Sql "SELECT Notes FROM Appointment WHERE AppointmentId=$appointment") -eq 'Edited') 'Appointment edit persists'
    $form.Notes='Stale';$null=Post 'EditAppointment' $form
    Check ((Sql "SELECT Notes FROM Appointment WHERE AppointmentId=$appointment") -eq 'Edited') 'Stale appointment edit rejected'
    $cancel=@{AppointmentId=$appointment;Expected=(AStamp $appointment);Reason='Customer cancelled'}
    $null=Post 'CancelAppointment' $cancel
    Check ((Sql "SELECT AppointmentStatus FROM Appointment WHERE AppointmentId=$appointment") -eq 'Cancelled') 'Cancellation retains appointment'
    Check ((Sql "SELECT COUNT(*) FROM AppointmentService WHERE AppointmentId=$appointment") -eq 2) 'Cancellation retains requested-service history'
    $form.Remove('AppointmentId');$form.Remove('Expected');$null=Post 'CreateAppointment' $form
    $appointment=[int](Sql "SELECT MAX(AppointmentId) FROM Appointment WHERE VehicleId=$vehicle")
    $checkin=@{AppointmentId=$appointment;Expected=(AStamp $appointment);Odometer=120}
    $null=Post 'CheckInAppointment' $checkin
    Check ([DBNull]::Value.Equals((Sql "SELECT CheckedInUtc FROM Appointment WHERE AppointmentId=$appointment"))) 'Future appointment cannot be checked in early'
    # Move only this test fixture to today to exercise the arrival transition.
    $today=[TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow,'Newfoundland Standard Time').ToString('yyyy-MM-dd')
    $null=Sql "UPDATE Appointment SET ScheduledStart='$($today)T10:00:00',ScheduledEnd='$($today)T11:00:00' WHERE AppointmentId=$appointment"
    $html=(GetPage '/Owner/Appointments').Content
    Check ($html.Contains("data-intake-open=`"checkin-$appointment`"") -and $html.Contains("data-intake-open=`"cancel-$appointment`"")) 'Eligible appointments expose Check In and Cancel actions in the table'
    $checkin.Expected=AStamp $appointment;$null=Post 'CheckInAppointment' $checkin
    Check ((Sql "SELECT AppointmentStatus FROM Appointment WHERE AppointmentId=$appointment") -eq 'Arrived') 'Check-in moves visit into service queue'
    Check ((Sql "SELECT COUNT(*) FROM VehicleOdometerHistory WHERE AppointmentId=$appointment") -eq 1) 'Check-in appends mileage with appointment link'
    $null=Post 'CheckInAppointment' $checkin
    Check ((Sql "SELECT COUNT(*) FROM VehicleOdometerHistory WHERE AppointmentId=$appointment") -eq 1) 'Repeated check-in cannot duplicate history'
    $null=Sql "UPDATE Appointment SET AppointmentStatus='Completed' WHERE AppointmentId=$appointment"
    $walkin=@{CustomerId=$next;VehicleId=$vehicle;IsWalkIn='true';Odometer=130;'ServiceIds[0]'=$service}
    $null=Post 'CreateAppointment' $walkin
    Check ((Sql "SELECT COUNT(*) FROM Appointment WHERE VehicleId=$vehicle AND AppointmentType='Walk-in' AND CheckedInUtc IS NOT NULL") -eq 1) 'Walk-in atomically creates appointment and check-in'
    $null=Sql "UPDATE Appointment SET AppointmentStatus='Completed' WHERE VehicleId=$vehicle AND AppointmentType='Walk-in';"
    $walkin.Remove('ServiceIds[0]')
    $walkin.Odometer=140
    $null=Post 'CreateAppointment' $walkin
    Check ((Sql "SELECT COUNT(*) FROM Appointment WHERE VehicleId=$vehicle AND AppointmentType='Walk-in' AND CheckedInUtc IS NOT NULL") -eq 2) 'Walk-in check-in succeeds when no service is selected'
    $pastDate=[DateTime]::ParseExact($today,'yyyy-MM-dd',[Globalization.CultureInfo]::InvariantCulture).AddDays(-7).ToString('yyyy-MM-dd')
    $null=Post 'CreateAppointment' @{CustomerId=$next;VehicleId=$vehicle;ScheduledDate=$pastDate;StartTime='09:00';EndTime='10:00';'ServiceIds[0]'=$service;Notes='Historical booking'}
    Check ((Sql "SELECT COUNT(*) FROM Appointment WHERE VehicleId=$vehicle AND ScheduledStart >= '$($pastDate)T00:00:00' AND ScheduledStart < '$($pastDate)T23:59:59' AND AppointmentType='Scheduled'") -eq 1) 'Past appointment date and time can be saved'
    Check ((Sql "SELECT COUNT(*) FROM AuditLogEntry WHERE EntityName='Vehicle' AND EntityId='$vehicle'") -ge 4) 'Vehicle changes audited'

    $token=Token (GetPage '/Owner/Appointments').Content
    $status=0;try{$null=Invoke-WebRequest "$BaseUrl/Owner/CheckInAppointment" -Method Post -Body @{AppointmentId=$appointment} -WebSession $session -UseBasicParsing}catch{$status=[int]$_.Exception.Response.StatusCode}
    Check ($status -eq 400) 'Missing anti-forgery token rejected'
    $null=Sql "INSERT AppRole(RoleKey,RoleName,DisplayOrder,IsSystemProtected,IsActive) VALUES(N'$mark',N'$mark',999,0,1); INSERT RolePermission(RoleId,PermissionId) SELECT N'$mark',PermissionId FROM Permission WHERE PermissionCode IN ('vehicles.view','appointments.view'); UPDATE Users SET Role=N'$mark' WHERE Id=$owner;"
    Check ((GetPage '/Owner/VehicleHistory').Content.Contains('name="Password"')) 'Role change invalidates the existing session'
    $reader=[int](Sql "INSERT Users(Email,UserName,PasswordHash,Role,IsActive,CreatedAt) SELECT N'$mark-reader',N'$mark-reader',PasswordHash,N'$mark',1,GETUTCDATE() FROM Users WHERE Email=N'$Login'; SELECT CAST(SCOPE_IDENTITY() AS int);")
    $session=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    $token=Token (GetPage '/Account/Login').Content
    try { $null=Invoke-WebRequest "$BaseUrl/Account/Login" -Method Post -Body @{Email="$mark-reader";Password=$Password;__RequestVerificationToken=$token} -WebSession $session -UseBasicParsing }
    catch { if([int]$_.Exception.Response.StatusCode -ne 403){throw} } # Landing dashboard is intentionally not granted.
    $html=(GetPage '/Owner/VehicleHistory').Content
    Check ($html.Contains('Vehicle Records') -and !$html.Contains('id="register-vehicle"')) 'Read-only permission hides vehicle creation'
    $html=(GetPage '/Owner/Appointments').Content
    Check ($html.Contains('data-calendar-mode') -and !$html.Contains('id="appointment-new"')) 'Read-only permission hides appointment creation'
    $status=0;try{$null=Invoke-WebRequest "$BaseUrl/Owner/RecordVehicleOdometer" -Method Post -Body @{VehicleId=$vehicle;Odometer=999;Expected='x';__RequestVerificationToken=$token} -WebSession $session -UseBasicParsing}catch{$status=[int]$_.Exception.Response.StatusCode}
    Check ($status -eq 403) 'Read-only user cannot bypass permission through direct POST'
    Write-Output 'Vehicle intake smoke tests completed.'
} finally {
    if($vehicle -gt 0){$null=Sql "DELETE AuditLogEntry WHERE (EntityName=N'Vehicle' AND EntityId=CONVERT(nvarchar(20),$vehicle)) OR (EntityName=N'Appointment' AND EntityId IN (SELECT CONVERT(nvarchar(20),AppointmentId) FROM Appointment WHERE VehicleId=$vehicle)); DELETE VehicleOdometerHistory WHERE VehicleId=$vehicle; DELETE QueueStatusHistory WHERE AppointmentId IN (SELECT AppointmentId FROM Appointment WHERE VehicleId=$vehicle); DELETE AppointmentService WHERE AppointmentId IN (SELECT AppointmentId FROM Appointment WHERE VehicleId=$vehicle); DELETE Appointment WHERE VehicleId=$vehicle; DELETE VehicleOwnership WHERE VehicleId=$vehicle; DELETE Vehicle WHERE VehicleId=$vehicle;"}
    if($customer -gt 0){$null=Sql "DELETE AuditLogEntry WHERE EntityName=N'Customer' AND EntityId IN (CONVERT(nvarchar(20),$customer),CONVERT(nvarchar(20),$next));"}
    $null=Sql "DELETE EmployeeProfile WHERE EmployeeProfileId=$staff; DELETE Service WHERE ServiceId IN ($service,$second); DELETE Customer WHERE CustomerId IN ($customer,$next); DELETE AccountSecurity WHERE UserId IN ($owner,$reader); DELETE Users WHERE Id IN ($owner,$reader); DELETE RolePermission WHERE RoleId=N'$mark'; DELETE AppRole WHERE RoleKey=N'$mark';"
    $db.Dispose()
}
