using Afrimine.Model.Entities;
using Afrimine.Model.Enums;
using Afrimine.Model.ViewModels;
using Afrimine.Repository;
using Afrimine.Services.BL.Interfaces;
using Afrimine.Services.DTOs;
using Afrimine.Services.Responses;
using Afrimine.Shared.Configs;
using Afrimine.Shared.ExternalServices;
using Afrimine.Shared.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using System.Text.Json;
using static Afrimine.Services.DTOs.SupplierDto;

namespace Afrimine.Services.BL.Implementation
{
    public class EquipmentService : IEquipmentService
    {
        private readonly IRepositoryManager _repository;
        private readonly IEquipmentRepository _equipment;
        private readonly IPayscrowService _payscrow;
        private readonly ICloudinaryService _cloudinary;
        private readonly UserManager<User> _userManager;
        private readonly AppConfig _config;

        public EquipmentService(
            IRepositoryManager repository,
            IEquipmentRepository equipment,
            IPayscrowService payscrow,
            ICloudinaryService cloudinary,
            UserManager<User> userManager,
            IOptions<AppConfig> config)
        {
            _repository = repository;
            _equipment = equipment;
            _payscrow = payscrow;
            _cloudinary = cloudinary;
            _userManager = userManager;
            _config = config.Value;
        }

        public async Task<ApiResponse<SupplierProfileResponseDto>> UpdateProfileAsync(string userId, SupplierProfileUpdateDto request)
        {
            var profile = await _equipment.GetSupplierProfileAsync(Guid.Parse(userId));
            if (profile is null)
                return ApiResponse<SupplierProfileResponseDto>.Fail("Profile not found.", 404);

            if (request.CompanyName is not null) profile.CompanyName = request.CompanyName;
            if (request.BusinessPhone is not null) profile.BusinessPhone = request.BusinessPhone;
            if (request.BusinessEmail is not null) profile.BusinessEmail = request.BusinessEmail;

            profile.BankName = request.BankName;
            profile.BankCode = request.BankCode;
            profile.BankAccountNumber = request.BankAccountNumber;
            profile.BankAccountName = request.BankAccountName;

            if (profile.OnboardingStep < 2) profile.OnboardingStep = 2;
            profile.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateSupplierProfile(profile);
            await _repository.SaveAsync();

            return ApiResponse<SupplierProfileResponseDto>.Ok(MapToSupplierProfileDto(profile));
        }

        public async Task<ApiResponse<string>> UpdateLocationAsync(string userId, SupplierLocationDto request)
        {
            var profile = await _equipment.GetSupplierProfileAsync(Guid.Parse(userId));
            if (profile is null) return ApiResponse<string>.Fail("Profile not found.", 404);

            profile.PrimaryBaseCity = request.PrimaryBaseCity;
            profile.YardAddress = request.YardAddress;
            profile.Latitude = request.Latitude;
            profile.Longitude = request.Longitude;
            if (profile.OnboardingStep < 3) profile.OnboardingStep = 3;
            profile.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateSupplierProfile(profile);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Location saved.");
        }

        public async Task<ApiResponse<string>> UploadDocumentAsync(string userId, SupplierDocumentUploadDto request)
        {
            var profile = await _equipment.GetSupplierProfileAsync(Guid.Parse(userId));
            if (profile is null) return ApiResponse<string>.Fail("Profile not found.", 404);

            if (!string.IsNullOrWhiteSpace(profile.CacCertificatePublicId))
                await _cloudinary.DeleteAsync(profile.CacCertificatePublicId);

            var result = await _cloudinary.UploadDocumentAsync(request.Document, $"afrimine/suppliers/{userId}/docs");
            if (!result.Success)
                return ApiResponse<string>.Fail($"Upload failed: {result.Error}", 400);

            profile.CacCertificateUrl = result.Url;
            profile.CacCertificatePublicId = result.PublicId;
            if (profile.OnboardingStep < 4) profile.OnboardingStep = 4;
            profile.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateSupplierProfile(profile);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Document uploaded.");
        }

        public async Task<ApiResponse<string>> SubmitForVerificationAsync(string userId)
        {
            var profile = await _equipment.GetSupplierProfileAsync(Guid.Parse(userId));
            if (profile is null) return ApiResponse<string>.Fail("Profile not found.", 404);

            if (profile.OnboardingStep < 4)
                return ApiResponse<string>.Fail("Please complete all onboarding steps first.", 400);

            profile.IsSubmitted = true;
            profile.KycSubmittedAt = DateTime.UtcNow;
            profile.Status = SupplierStatus.Pending;
            profile.OnboardingStep = 5;
            profile.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateSupplierProfile(profile);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Submitted for verification. Our field agents will contact you within 24 hours.");
        }

        public async Task<ApiResponse<SupplierStatusDto>> GetStatusAsync(string userId)
        {
            var profile = await _equipment.GetSupplierProfileAsync(Guid.Parse(userId));
            if (profile is null) return ApiResponse<SupplierStatusDto>.Fail("Profile not found.", 404);

            return ApiResponse<SupplierStatusDto>.Ok(new SupplierStatusDto
            {
                Status = profile.Status.ToString(),
                RejectionReason = profile.RejectionReason,
                OnboardingStep = profile.OnboardingStep,
                IsSubmitted = profile.IsSubmitted
            });
        }

        public async Task<ApiResponse<SupplierProfileResponseDto>> GetProfileAsync(string userId)
        {
            var profile = await _equipment.GetSupplierProfileAsync(Guid.Parse(userId));
            if (profile is null) return ApiResponse<SupplierProfileResponseDto>.Fail("Profile not found.", 404);
            return ApiResponse<SupplierProfileResponseDto>.Ok(MapToSupplierProfileDto(profile));
        }

        // ── Assets ────────────────────────────────────────────────────────────
        public async Task<ApiResponse<AssetResponseDto>> CreateAssetAsync(Guid supplierId, CreateAssetDto request)
        {
            var asset = new Asset
            {
                SupplierId = supplierId,
                MachineType = request.MachineType,
                Brand = request.Brand,
                Model = request.Model,
                YearOfManufacture = request.YearOfManufacture,
                EngineHours = request.EngineHours,
                HasCertifiedOperator = request.HasCertifiedOperator,
                DailyRentalRate = request.DailyRentalRate,
                MobilizationFeePerKm = request.MobilizationFeePerKm,
                Description = request.Description
            };

            await _equipment.CreateAssetAsync(asset);
            await _repository.SaveAsync();

            return ApiResponse<AssetResponseDto>.Ok(MapToAssetDto(asset), 201, "Asset created.");
        }

        public async Task<ApiResponse<IEnumerable<AssetResponseDto>>> GetAssetsAsync(Guid supplierId)
        {
            var assets = await _equipment.GetAssetsBySupplierAsync(supplierId);
            return ApiResponse<IEnumerable<AssetResponseDto>>.Ok(assets.Select(MapToAssetDto));
        }

        public async Task<ApiResponse<AssetResponseDto>> GetAssetAsync(Guid userId, string role, Guid assetId)
        {
            var asset = await _equipment.GetAssetAsync(assetId);
            if (asset is null)
                return ApiResponse<AssetResponseDto>.Fail("Asset not found.", 404);

            // Buyers can view any available asset
            if (role.Equals(RoleType.Buyer.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponse<AssetResponseDto>.Ok(MapToAssetDto(asset));
            }

            // Vendors can only view their own assets
            if (asset.SupplierId != userId)
                return ApiResponse<AssetResponseDto>.Fail("Access denied.", 403);

            return ApiResponse<AssetResponseDto>.Ok(MapToAssetDto(asset));
        }

        public async Task<ApiResponse<AssetResponseDto>> UpdateAssetAsync(
            Guid supplierId, Guid assetId, UpdateAssetDto request)
        {
            var asset = await _equipment.GetAssetAsync(assetId);
            if (asset is null) return ApiResponse<AssetResponseDto>.Fail("Asset not found.", 404);
            if (asset.SupplierId != supplierId) return ApiResponse<AssetResponseDto>.Fail("Access denied.", 403);

            if (request.Brand is not null) asset.Brand = request.Brand;
            if (request.Model is not null) asset.Model = request.Model;
            if (request.EngineHours.HasValue) asset.EngineHours = request.EngineHours.Value;
            if (request.DailyRentalRate.HasValue) asset.DailyRentalRate = request.DailyRentalRate.Value;
            if (request.MobilizationFeePerKm.HasValue) asset.MobilizationFeePerKm = request.MobilizationFeePerKm.Value;
            if (request.Description is not null) asset.Description = request.Description;
            if (request.Status.HasValue) asset.Status = request.Status.Value;
            asset.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateAsset(asset);
            await _repository.SaveAsync();

            return ApiResponse<AssetResponseDto>.Ok(MapToAssetDto(asset));
        }

        public async Task<ApiResponse<string>> DeleteAssetAsync(Guid supplierId, Guid assetId)
        {
            var asset = await _equipment.GetAssetAsync(assetId);
            if (asset is null) return ApiResponse<string>.Fail("Asset not found.", 404);
            if (asset.SupplierId != supplierId) return ApiResponse<string>.Fail("Access denied.", 403);

            asset.IsDeleted = true;
            asset.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateAsset(asset);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Asset removed.");
        }

        public async Task<ApiResponse<AssetResponseDto>> UploadAssetPhotosAsync(
            Guid supplierId, Guid assetId, AssetPhotoUploadDto request)
        {
            var asset = await _equipment.GetAssetAsync(assetId);
            if (asset is null) return ApiResponse<AssetResponseDto>.Fail("Asset not found.", 404);
            if (asset.SupplierId != supplierId) return ApiResponse<AssetResponseDto>.Fail("Access denied.", 403);

            if (request.FrontPhoto is not null)
            {
                if (!string.IsNullOrWhiteSpace(asset.FrontPhotoPublicId))
                    await _cloudinary.DeleteAsync(asset.FrontPhotoPublicId);
                var r = await _cloudinary.UploadImageAsync(request.FrontPhoto, $"afrimine/assets/{assetId}");
                if (r.Success) { asset.FrontPhotoUrl = r.Url; asset.FrontPhotoPublicId = r.PublicId; }
            }

            if (request.SidePhoto is not null)
            {
                if (!string.IsNullOrWhiteSpace(asset.SidePhotoPublicId))
                    await _cloudinary.DeleteAsync(asset.SidePhotoPublicId);
                var r = await _cloudinary.UploadImageAsync(request.SidePhoto, $"afrimine/assets/{assetId}");
                if (r.Success) { asset.SidePhotoUrl = r.Url; asset.SidePhotoPublicId = r.PublicId; }
            }

            if (request.SerialPlatePhoto is not null)
            {
                if (!string.IsNullOrWhiteSpace(asset.SerialPlatePublicId))
                    await _cloudinary.DeleteAsync(asset.SerialPlatePublicId);
                var r = await _cloudinary.UploadImageAsync(request.SerialPlatePhoto, $"afrimine/assets/{assetId}");
                if (r.Success) { asset.SerialPlatePhotoUrl = r.Url; asset.SerialPlatePublicId = r.PublicId; }
            }

            asset.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateAsset(asset);
            await _repository.SaveAsync();

            return ApiResponse<AssetResponseDto>.Ok(MapToAssetDto(asset));
        }

        public async Task<ApiResponse<AssetPricingDto>> GetAssetPricingAsync(
            Guid assetId, int totalDays, double distanceKm, string currency = "NGN")
        {
            var asset = await _equipment.GetAssetAsync(assetId);
            if (asset is null) return ApiResponse<AssetPricingDto>.Fail("Asset not found.", 404);

            var rentalFee = asset.DailyRentalRate * totalDays;
            var mobilizationFee = asset.MobilizationFeePerKm * (decimal)distanceKm;
            var total = rentalFee + mobilizationFee;
            var platformFee = Math.Round(total * 0.15m, 2);
            var supplierPayout = total - platformFee;

            // Get PayScrow charges preview (miner bears charge = merchantChargePercentage 0)
            var charges = await _payscrow.CalculateChargesAsync(currency, total, 0);

            return ApiResponse<AssetPricingDto>.Ok(new AssetPricingDto
            {
                TotalDays = totalDays,
                DistanceKm = distanceKm,
                DailyRentalRate = asset.DailyRentalRate,
                RentalFee = rentalFee,
                MobilizationFee = mobilizationFee,
                PlatformFee = platformFee,
                TotalAmount = total,
                SupplierPayout = supplierPayout,
                Currency = currency,
                PayscrowCharge = charges.Success ? charges.CustomerCharge : 0,
                TotalPayable = charges.Success ? charges.GrandTotalPayable : total
            });
        }

        // ── Operators ─────────────────────────────────────────────────────────
        public async Task<ApiResponse<OperatorResponseDto>> CreateOperatorAsync(
            Guid supplierId, CreateOperatorDto request)
        {
            var op = new Operator
            {
                SupplierId = supplierId,
                FullName = request.FullName,
                PhoneNumber = request.PhoneNumber,
                LicenseNumber = request.LicenseNumber,
                LicenseCategory = request.LicenseCategory,
                YearsOfExperience = request.YearsOfExperience
            };

            if (request.LicenseDocument is not null)
            {
                var r = await _cloudinary.UploadDocumentAsync(request.LicenseDocument, $"afrimine/operators/{supplierId}");
                if (r.Success) { op.LicenseDocumentUrl = r.Url; op.LicenseDocumentPublicId = r.PublicId; }
            }

            await _equipment.CreateOperatorAsync(op);
            await _repository.SaveAsync();

            return ApiResponse<OperatorResponseDto>.Ok(MapToOperatorDto(op), 201, "Operator added.");
        }

        public async Task<ApiResponse<IEnumerable<OperatorResponseDto>>> GetOperatorsAsync(Guid supplierId)
        {
            var operators = await _equipment.GetOperatorsBySupplierAsync(supplierId);
            return ApiResponse<IEnumerable<OperatorResponseDto>>.Ok(operators.Select(MapToOperatorDto));
        }

        public async Task<ApiResponse<OperatorResponseDto>> UpdateOperatorAsync(
            Guid supplierId, Guid operatorId, CreateOperatorDto request)
        {
            var op = await _equipment.GetOperatorAsync(operatorId);
            if (op is null) return ApiResponse<OperatorResponseDto>.Fail("Operator not found.", 404);
            if (op.SupplierId != supplierId) return ApiResponse<OperatorResponseDto>.Fail("Access denied.", 403);

            op.FullName = request.FullName;
            op.PhoneNumber = request.PhoneNumber;
            op.LicenseNumber = request.LicenseNumber;
            op.YearsOfExperience = request.YearsOfExperience;
            op.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateOperator(op);
            await _repository.SaveAsync();

            return ApiResponse<OperatorResponseDto>.Ok(MapToOperatorDto(op));
        }

        public async Task<ApiResponse<string>> AssignOperatorToAssetAsync(
            Guid supplierId, Guid assetId, Guid operatorId)
        {
            var asset = await _equipment.GetAssetAsync(assetId);
            if (asset is null || asset.SupplierId != supplierId)
                return ApiResponse<string>.Fail("Asset not found.", 404);

            var op = await _equipment.GetOperatorAsync(operatorId);
            if (op is null || op.SupplierId != supplierId)
                return ApiResponse<string>.Fail("Operator not found.", 404);

            await _equipment.AssignOperatorAsync(new AssetOperator
            {
                AssetId = assetId,
                OperatorId = operatorId,
                IsPrimary = true
            });
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Operator assigned.");
        }

        public async Task<ApiResponse<string>> AddGuarantorAsync(
            Guid supplierId, Guid operatorId, CreateGuarantorDto request)
        {
            var op = await _equipment.GetOperatorAsync(operatorId);
            if (op is null || op.SupplierId != supplierId)
                return ApiResponse<string>.Fail("Operator not found.", 404);

            var existingCount = await _equipment.CountGuarantorsAsync(operatorId);
            if (existingCount >= 2)
                return ApiResponse<string>.Fail("Maximum of 2 guarantors allowed per operator.", 400);

            await _equipment.AddGuarantorAsync(new Guarantor
            {
                OperatorId = operatorId,
                FullName = request.FullName,
                PhoneNumber = request.PhoneNumber,
                Occupation = request.Occupation,
                IdType = request.IdType,
                IdNumber = request.IdNumber
            });
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Guarantor added.");
        }

        public async Task<ApiResponse<string>> SubmitVettingAsync(
            Guid supplierId, Guid operatorId, VettingSubmitDto request)
        {
            var op = await _equipment.GetOperatorAsync(operatorId);
            if (op is null || op.SupplierId != supplierId)
                return ApiResponse<string>.Fail("Operator not found.", 404);

            var answers = JsonSerializer.Serialize(request);
            op.VettingAnswers = answers;
            op.VettingStatus = VettingStatus.Submitted;

            // Auto-score: pass if experience >= 3 years and answers are substantive
            var passed = op.YearsOfExperience >= 3
                && !string.IsNullOrWhiteSpace(request.TerrainKnowledgeAnswer)
                && request.TerrainKnowledgeAnswer.Length >= 20;

            op.PassedVetting = passed;
            op.VettingStatus = passed ? VettingStatus.Passed : VettingStatus.Failed;
            op.UpdatedAt = DateTime.UtcNow;

            _equipment.UpdateOperator(op);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok(passed ? "Vetting passed." : "Vetting failed. Minimum 3 years experience and detailed answers required.");
        }

        public async Task<ApiResponse<VettingStatusDto>> GetVettingStatusAsync(Guid operatorId)
        {
            var op = await _equipment.GetOperatorAsync(operatorId);
            if (op is null) return ApiResponse<VettingStatusDto>.Fail("Operator not found.", 404);

            return ApiResponse<VettingStatusDto>.Ok(new VettingStatusDto
            {
                Status = op.VettingStatus.ToString(),
                PassedVetting = op.PassedVetting,
                Feedback = op.PassedVetting
                    ? "Operator passed all vetting criteria."
                    : "Operator must have 3+ years experience and provide detailed terrain knowledge answers."
            });
        }

        // ── Bookings ──────────────────────────────────────────────────────────

        public async Task<ApiResponse<BookingResponseDto>> CreateBookingAsync(string minerId, CreateBookingDto request)
        {
            var asset = await _equipment.GetAssetAsync(request.AssetId);
            if (asset is null) return ApiResponse<BookingResponseDto>.Fail("Asset not found.", 404);
            if (asset.Status != AssetStatus.Available)
                return ApiResponse<BookingResponseDto>.Fail("Asset is not available.", 409);

            var miner = await _userManager.FindByIdAsync(minerId);
            if (miner is null) return ApiResponse<BookingResponseDto>.Fail("Miner not found.", 404);

            var totalDays = (int)(request.EndDate - request.StartDate).TotalDays;
            if (totalDays <= 0) return ApiResponse<BookingResponseDto>.Fail("Invalid date range.", 400);

            var rentalFee = asset.DailyRentalRate * totalDays;
            var mobilizationFee = asset.MobilizationFeePerKm * (decimal)request.DistanceKm;
            var total = rentalFee + mobilizationFee;
            var platformFee = Math.Round(total * 0.15m, 2);
            var supplierPayout = total - platformFee;
            var milestone1 = Math.Round(supplierPayout * 0.20m, 2);
            var milestone2 = Math.Round(supplierPayout * 0.40m, 2);
            var milestone3 = supplierPayout - milestone1 - milestone2;

            // No PayScrow transaction yet: the buyer can only pay after the supplier approves
            // (see ApproveBookingAsync, which creates the payment link).
            var booking = new Booking
            {
                AssetId = request.AssetId,
                MinerId = minerId,
                MinerPhone = request.MinerPhone,
                SupplierId = asset.SupplierId,
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                TotalDays = totalDays,
                DistanceKm = request.DistanceKm,
                RentalFee = rentalFee,
                MobilizationFee = mobilizationFee,
                TotalAmount = total,
                PlatformFee = platformFee,
                SupplierPayout = supplierPayout,
                SiteAddress = request.SiteAddress,
                SiteLatitude = request.SiteLatitude,
                SiteLongitude = request.SiteLongitude,
                Currency = request.Currency,
                Milestone1Amount = milestone1,
                Milestone2Amount = milestone2,
                Milestone3Amount = milestone3,
                PayscrowStatus = PayscrowTransactionStatus.Pending,
                LogisticsType = request.LogisticsType
            };

            await _equipment.CreateBookingAsync(booking);
            await _repository.SaveAsync();

            return ApiResponse<BookingResponseDto>.Ok(MapToBookingDto(booking), 201,
                "Booking request sent to the supplier. You can pay once they approve it.");
        }

        /// <summary>
        /// Creates the PayScrow escrow transaction for an approved booking and stores the payment link.
        /// Returns null on success, or PayScrow's error message.
        /// </summary>
        private async Task<string?> CreatePayscrowTransactionAsync(Booking booking)
        {
            var miner = booking.Miner ?? await _userManager.FindByIdAsync(booking.MinerId);
            if (miner is null) return "Buyer account not found.";
            var asset = booking.Asset ?? await _equipment.GetAssetAsync(booking.AssetId);
            if (asset is null) return "Asset not found.";
            var supplierProfile = await _equipment.GetSupplierProfileAsync(booking.SupplierId);
            var currency = booking.Currency ?? "NGN";

            // New reference per attempt, so a retry after a failed call isn't rejected as a duplicate.
            var txRef = $"AFRIMINE-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}";

            var payscrowRequest = new PayscrowCreateTransactionRequest
            {
                TransactionReference = txRef,
                MerchantEmailAddress = supplierProfile?.BusinessEmail ?? string.Empty,
                MerchantPhoneNo = supplierProfile?.BusinessPhone,
                MerchantName = supplierProfile?.CompanyName ?? "Equipment Supplier",
                CustomerEmailAddress = miner.Email!,
                CustomerPhoneNo = booking.MinerPhone ?? miner.PhoneNumber,
                CustomerName = miner.FullName,
                CurrencyCode = currency,
                MerchantChargePercentage = 0,
                ReturnUrl = _config.PayscrowReturnUrl,
                WebhookNotificationUrl = _config.PayscrowWebhookUrl,
                Items = new List<PayscrowItem>
                {
                    new()
                    {
                        Name = $"{asset.Brand} {asset.Model} Rental",
                        Description = $"{booking.TotalDays} day(s) rental + mobilization",
                        Quantity = 1,
                        Price = booking.TotalAmount
                    }
                }
            };

            // Settlement goes to the platform escrow account, not the supplier
            var charges = await _payscrow.CalculateChargesAsync(currency, booking.TotalAmount, 0);
            if (charges.Success)
            {
                payscrowRequest.SettlementAccounts = new List<PayscrowSettlementAccount>
                {
                    new()
                    {
                        BankCode = ESCROW_BANK_CODE,
                        AccountNumber = ESCROW_ACCOUNT_NUMBER,
                        AccountName = ESCROW_ACCOUNT_NAME,
                        Amount = charges.TotalSettlementAmount
                    }
                };
            }

            var result = await _payscrow.CreateTransactionAsync(payscrowRequest);
            if (!result.Success) return result.Error ?? "PayScrow did not create the transaction.";

            booking.PayscrowTransactionReference = txRef;
            booking.PayscrowTransactionNumber = result.TransactionNumber;
            booking.PayscrowPaymentLink = result.PaymentLink;
            booking.PayscrowStatus = PayscrowTransactionStatus.Pending;
            booking.PaymentStatus = BookingPaymentStatus.AwaitingPayment;
            booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
            return null;
        }

        /// <summary>
        /// Lifecycle steps after approval move money or equipment, so they need a paid booking.
        /// Checks PayScrow first in case the payment webhook hasn't reached us yet.
        /// </summary>
        private async Task<ApiResponse<string>?> RequirePaidAsync(Booking booking, string action)
        {
            if (await SyncPaymentStatusFromPayscrowAsync(booking))
                await _repository.SaveAsync();

            return booking.PaymentStatus switch
            {
                BookingPaymentStatus.AwaitingPayment or BookingPaymentStatus.Failed =>
                    ApiResponse<string>.Fail($"The buyer hasn't paid for this booking yet. You can {action} once payment is confirmed.", 409),
                BookingPaymentStatus.RefundPending or BookingPaymentStatus.Refunded =>
                    ApiResponse<string>.Fail($"This booking's payment is being refunded to the buyer, so you can't {action}.", 409),
                _ => null
            };
        }

        public async Task<ApiResponse<IEnumerable<BookingResponseDto>>> GetBookingsAsync(
            string userId, string? status)
        {
            BookingStatus? statusEnum = null;
            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<BookingStatus>(status, true, out var s))
                statusEnum = s;

            // Pick up payments whose webhook never reached us (as buyer or as supplier).
            await SyncAwaitingBookingsAsync(null, userId);
            if (Guid.TryParse(userId, out var asSupplier))
                await SyncAwaitingBookingsAsync(asSupplier, null);

            var bookings = await _equipment.GetBookingsAsync(userId, statusEnum);
            return ApiResponse<IEnumerable<BookingResponseDto>>.Ok(bookings.Select(MapToBookingDto));
        }

        public async Task<ApiResponse<BookingDetailDto>> GetBookingDetailAsync(string userId, Guid bookingId)
        {
            var supplierId = Guid.Parse(userId);
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<BookingDetailDto>.Fail("Booking not found.", 404);
            if (booking.MinerId != userId && booking.SupplierId != supplierId)
                return ApiResponse<BookingDetailDto>.Fail("Access denied.", 403);

            if (await SyncPaymentStatusFromPayscrowAsync(booking))
                await _repository.SaveAsync();

            return ApiResponse<BookingDetailDto>.Ok(MapToBookingDetailDto(booking));
        }

        public async Task<ApiResponse<BookingResponseDto>> ApproveBookingAsync(Guid supplierId, Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<BookingResponseDto>.Fail("Booking not found.", 404);
            if (booking.SupplierId != supplierId) return ApiResponse<BookingResponseDto>.Fail("Access denied.", 403);
            if (booking.Status != BookingStatus.Pending)
                return ApiResponse<BookingResponseDto>.Fail("Booking is not in pending state.", 409);

            // Approval opens payment: create the PayScrow transaction now. Bookings made before
            // this flow already have one, so they keep it.
            if (string.IsNullOrWhiteSpace(booking.PayscrowTransactionNumber))
            {
                var error = await CreatePayscrowTransactionAsync(booking);
                if (error is not null)
                    return ApiResponse<BookingResponseDto>.Fail(
                        $"Couldn't create the payment link, so the booking was not approved: {error}. Please try again.", 502);
            }

            booking.Status = BookingStatus.Approved;
            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);

            // Mark asset as rented
            var asset = await _equipment.GetAssetAsync(booking.AssetId);
            if (asset is not null)
            {
                asset.Status = AssetStatus.Rented;
                _equipment.UpdateAsset(asset);
            }

            await _repository.SaveAsync();
            return ApiResponse<BookingResponseDto>.Ok(MapToBookingDto(booking), 200,
                "Booking approved. The buyer can now pay.");
        }

        public async Task<ApiResponse<string>> DeclineBookingAsync(
            Guid supplierId, Guid bookingId, DeclineBookingDto request)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);
            if (booking.SupplierId != supplierId) return ApiResponse<string>.Fail("Access denied.", 403);
            if (booking.Status is not (BookingStatus.Pending or BookingStatus.Approved))
                return ApiResponse<string>.Fail($"A booking that is {booking.Status} can't be declined.", 409);

            if (await SyncPaymentStatusFromPayscrowAsync(booking))
                await _repository.SaveAsync();
            if (BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus))
                return ApiResponse<string>.Fail("The buyer has already paid for this booking. Raise a dispute so the buyer can be refunded.", 409);

            var wasApproved = booking.Status == BookingStatus.Approved;
            booking.Status = BookingStatus.Declined;
            booking.DeclineReason = request.Reason;
            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);

            // Approval marked the machine Rented; free it again.
            if (wasApproved)
            {
                var asset = await _equipment.GetAssetAsync(booking.AssetId);
                if (asset is not null && asset.Status == AssetStatus.Rented)
                {
                    asset.Status = AssetStatus.Available;
                    _equipment.UpdateAsset(asset);
                }
            }
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Booking declined.");
        }

        // ── Logistics & Milestones ─────────────────────────────────────────────
        public async Task<ApiResponse<string>> DispatchBookingAsync(Guid supplierId, Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);
            if (booking.SupplierId != supplierId) return ApiResponse<string>.Fail("Access denied.", 403);
            if (booking.Status != BookingStatus.Approved)
                return ApiResponse<string>.Fail("Booking must be approved before dispatch.", 409);
            if (await RequirePaidAsync(booking, "dispatch the machine") is { } unpaid) return unpaid;

            booking.LogisticsStatus = LogisticsStatus.Dispatched;
            booking.Status = BookingStatus.Active;
            booking.UpdatedAt = DateTime.UtcNow;

            if (booking.LogisticsType == LogisticsType.SupplierOwned)
            {
                // Equipment business: supplier uses their own low-bed truck
                // No external call needed — supplier manages their own transport
                _equipment.UpdateBooking(booking);
                await _repository.SaveAsync();
                return ApiResponse<string>.Ok("Dispatch confirmed. You are responsible for delivering the equipment to site.");
            }
            else
            {
                // Minerals business: platform pings nearest vetted 3PL partner
                // TODO: Call 3PL partner API here when partnerships are established
                booking.ThirdPartyLogisticsRef = $"3PL-{Guid.NewGuid():N[..8].ToUpper()}";
                _equipment.UpdateBooking(booking);
                await _repository.SaveAsync();
                return ApiResponse<string>.Ok("3PL logistics partner has been notified for pickup and delivery.");
            }
        }

        public async Task<ApiResponse<LogisticsStatusDto>> GetLogisticsStatusAsync(Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<LogisticsStatusDto>.Fail("Booking not found.", 404);

            return ApiResponse<LogisticsStatusDto>.Ok(new LogisticsStatusDto
            {
                Status = booking.LogisticsStatus.ToString(),
                TrackingData = booking.TrackingData,
                GitInsuranceActive = booking.GitInsuranceActive,
                InsuranceCertificateUrl = booking.InsuranceCertificateUrl
            });
        }

        public async Task<ApiResponse<TrackingDto>> GetTrackingAsync(Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<TrackingDto>.Fail("Booking not found.", 404);

            TrackingDto? tracking = null;
            if (!string.IsNullOrWhiteSpace(booking.TrackingData))
                tracking = JsonSerializer.Deserialize<TrackingDto>(booking.TrackingData);

            return ApiResponse<TrackingDto>.Ok(tracking ?? new TrackingDto { Status = "No tracking data available" });
        }

        public async Task<ApiResponse<string>> TriggerInsuranceAsync(Guid supplierId, Guid bookingId, string type)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);
            if (booking.SupplierId != supplierId) return ApiResponse<string>.Fail("Access denied.", 403);

            // TODO: Call Leadway/AXA API
            if (type.ToUpper() == "PAR")
            {
                booking.ParInsuranceActive = true;
                booking.ParInsurancePolicyNumber = $"PAR-{Guid.NewGuid():N[..8].ToUpper()}";
            }
            else
            {
                booking.GitInsuranceActive = true;
                booking.InsurancePolicyNumber = $"GIT-{Guid.NewGuid():N[..8].ToUpper()}";
            }

            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok($"{type.ToUpper()} Insurance activated.");
        }

        public async Task<ApiResponse<string>> SiteArrivalSignOffAsync(string buyerId, Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);

            // Only the buyer (miner) on this booking can confirm site arrival.
            if (!string.Equals(booking.MinerId, buyerId, StringComparison.OrdinalIgnoreCase))
                return ApiResponse<string>.Fail("Only the buyer on this booking can confirm site arrival.", 403);
            if (await RequirePaidAsync(booking, "confirm site arrival") is { } unpaid) return unpaid;
            if (booking.Milestone1Status == MilestoneStatus.Released)
                return ApiResponse<string>.Fail("Site arrival was already confirmed; Milestone 1 has been released.", 409);

            booking.LogisticsStatus = LogisticsStatus.Arrived;
            booking.Milestone1Status = MilestoneStatus.Pending;
            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);

            // Release Milestone 1 (20%) to supplier wallet
            await ReleaseMilestoneAsync(booking, 1);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Site arrival confirmed. Milestone 1 (20%) released to supplier.");
        }

        public async Task<ApiResponse<string>> SubmitDailyCheckAsync(
Guid supplierId, Guid bookingId, DailyCheckDto request)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);
            if (booking.SupplierId != supplierId)
                return ApiResponse<string>.Fail("Access denied.", 403);
            if (await RequirePaidAsync(booking, "submit daily checks") is { } unpaid) return unpaid;

            await _equipment.AddDailyCheckAsync(new DailyCheck
            {
                BookingId = bookingId,
                CheckDate = DateTime.UtcNow,
                EngineOilChecked = request.EngineOilChecked,
                HydraulicFluidChecked = request.HydraulicFluidChecked,
                CoolingSystemChecked = request.CoolingSystemChecked,
                UndercarriageChecked = request.UndercarriageChecked,
                GreaseChecked = request.GreaseChecked,
                Notes = request.Notes,
                CheckedByOperatorId = request.CheckedByOperatorId
            });

            // Auto-release Milestone 2 on Day 5 if no active disputes
            var dayNumber = (int)(DateTime.UtcNow - booking.StartDate).TotalDays + 1;
            if (dayNumber >= 5 && booking.Milestone2Status == MilestoneStatus.Locked)
            {
                var hasDispute = booking.Disputes.Any(d => d.Status == DisputeStatus.Open);
                if (!hasDispute)
                {
                    booking.Milestone2Status = MilestoneStatus.Pending;
                    await ReleaseMilestoneAsync(booking, 2);
                    _equipment.UpdateBooking(booking);
                }
            }

            await _repository.SaveAsync();
            return ApiResponse<string>.Ok("Daily check submitted.");
        }

        public async Task<ApiResponse<IEnumerable<MilestoneDto>>> GetMilestonesAsync(Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<IEnumerable<MilestoneDto>>.Fail("Booking not found.", 404);

            return ApiResponse<IEnumerable<MilestoneDto>>.Ok(new List<MilestoneDto>
            {
                new() { Name = "Milestone 1 - Site Arrival (20%)", Amount = booking.Milestone1Amount,
                    Status = booking.Milestone1Status.ToString(), ReleasedAt = booking.Milestone1ReleasedAt,
                    Description = "Released upon confirmed arrival at mining site." },
                new() { Name = "Milestone 2 - Mid-Term (40%)", Amount = booking.Milestone2Amount,
                    Status = booking.Milestone2Status.ToString(), ReleasedAt = booking.Milestone2ReleasedAt,
                    Description = "Released automatically on Day 5 if no disputes." },
                new() { Name = "Milestone 3 - Completion (40%)", Amount = booking.Milestone3Amount,
                    Status = booking.Milestone3Status.ToString(), ReleasedAt = booking.Milestone3ReleasedAt,
                    Description = "Released on lease completion and return clearance." }
            });
        }

        public async Task<ApiResponse<string>> ReturnClearanceAsync(string userId, Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);

            var supplierId = Guid.Parse(userId);
            if (booking.SupplierId != supplierId && booking.MinerId != userId)
                return ApiResponse<string>.Fail("Access denied.", 403);
            if (await RequirePaidAsync(booking, "confirm return clearance") is { } unpaid) return unpaid;
            if (booking.Milestone3Status == MilestoneStatus.Released)
                return ApiResponse<string>.Fail("Return clearance was already confirmed; Milestone 3 has been released.", 409);

            booking.Status = BookingStatus.Completed;
            booking.LogisticsStatus = LogisticsStatus.Returned;
            booking.Milestone3Status = MilestoneStatus.Pending;
            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);

            // Release Milestone 3 (40%)
            await ReleaseMilestoneAsync(booking, 3);

            // Free up asset
            var asset = await _equipment.GetAssetAsync(booking.AssetId);
            if (asset is not null) { asset.Status = AssetStatus.Available; _equipment.UpdateAsset(asset); }

            await _repository.SaveAsync();
            return ApiResponse<string>.Ok("Return clearance confirmed. Milestone 3 (40%) released.");
        }

        public async Task<ApiResponse<PaymentBreakdownDto>> GetPaymentBreakdownAsync(Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<PaymentBreakdownDto>.Fail("Booking not found.", 404);

            return ApiResponse<PaymentBreakdownDto>.Ok(new PaymentBreakdownDto
            {
                TotalEscrow = booking.TotalAmount,
                PlatformFee = booking.PlatformFee,
                SupplierShare = booking.SupplierPayout,
                Milestone1Amount = booking.Milestone1Amount,
                Milestone2Amount = booking.Milestone2Amount,
                Milestone3Amount = booking.Milestone3Amount,
                Currency = booking.Currency ?? "NGN"
            });
        }

        // ── Disputes ──────────────────────────────────────────────────────────
        public async Task<ApiResponse<string>> RaiseDisputeAsync(
            string userId, Guid bookingId, BookingDisputeDto request)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);

             var supplierId = Guid.Parse(userId);

            if (booking.MinerId != userId && booking.SupplierId != supplierId)
                return ApiResponse<string>.Fail("Access denied.", 403);

            var dispute = new BookingDispute
            {
                BookingId = bookingId,
                RaisedById = userId,
                RaisedByRole = request.RaisedByRole,
                Description = request.Description,
                Status = DisputeStatus.Open
            };

            // Also raise on PayScrow if transaction exists
            if (!string.IsNullOrWhiteSpace(booking.PayscrowTransactionNumber))
            {
                var raised = await _payscrow.RaiseDisputeAsync(
                    booking.PayscrowTransactionNumber, request.RaisedByRole, request.Description);
                if (raised) dispute.PayscrowDisputeRef = booking.PayscrowTransactionNumber;
            }

            booking.FundsFrozen = true;
            booking.FundsFrozenAt = DateTime.UtcNow;
            booking.FundsFrozenReason = "Dispute opened";
            if (BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus)
                && booking.PaymentStatus is not (BookingPaymentStatus.Refunded or BookingPaymentStatus.RefundPending))
            {
                booking.PaymentStatus = BookingPaymentStatus.Disputed;
                booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
            }
            _equipment.UpdateBooking(booking);

            await _equipment.AddDisputeAsync(dispute);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok("Dispute raised. Our team will review within 24 hours.");
        }

        public async Task<ApiResponse<IEnumerable<BookingDisputeResponseDto>>> GetBookingDisputesAsync(Guid bookingId)
        {
            var disputes = await _equipment.GetBookingDisputesAsync(bookingId);
            return ApiResponse<IEnumerable<BookingDisputeResponseDto>>.Ok(disputes.Select(MapToDisputeDto));
        }

        public async Task<ApiResponse<IEnumerable<BookingDisputeResponseDto>>> GetAllSupplierDisputesAsync(Guid supplierId)
        {
            var disputes = await _equipment.GetSupplierDisputesAsync(supplierId);
            return ApiResponse<IEnumerable<BookingDisputeResponseDto>>.Ok(disputes.Select(MapToDisputeDto));
        }

        // ── Wallet ────────────────────────────────────────────────────────────
        public async Task<ApiResponse<WalletBalanceDto>> GetWalletBalanceAsync(Guid supplierId)
        {
            var wallet = await GetReconciledWalletAsync(supplierId);

            return ApiResponse<WalletBalanceDto>.Ok(new WalletBalanceDto
            {
                AvailableBalance = wallet.AvailableBalance,
                PendingBalance = wallet.PendingBalance,
                Currency = wallet.Currency
            });
        }

        // ── Withdrawal 2FA (email OTP) ────────────────────────────────────────
        private const int WithdrawalOtpExpiryMinutes = 5;
        private const int WithdrawalOtpMaxAttempts = 5;
        private static readonly TimeSpan WithdrawalOtpResendCooldown = TimeSpan.FromSeconds(60);

        // Binds a code to one exact amount + currency, so a code issued for 1,000 can't confirm 1,000,000.
        private string WithdrawalBindingHash(Guid supplierId, decimal amount, string? currency) =>
            TokenHelpers.HashToken(
                $"{supplierId}|{amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}|{(currency ?? "NGN").Trim().ToUpperInvariant()}",
                _config.JwtKey);

        private static bool HashesEqual(string? a, string? b) =>
            a is not null && b is not null &&
            System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));

        private static string MaskEmail(string email)
        {
            var at = email.IndexOf('@');
            if (at <= 1) return email;
            return $"{email[0]}{new string('*', Math.Max(1, at - 2))}{email[at - 1]}{email[at..]}";
        }

        private async Task<(decimal Withdrawable, decimal Frozen, SupplierWallet? Wallet)> GetWithdrawableAsync(Guid supplierId)
        {
            var wallet = await _equipment.GetWalletAsync(supplierId);
            if (wallet is null) return (0, 0, null);
            var frozen = Math.Min(await _equipment.GetFrozenAmountAsync(supplierId), wallet.AvailableBalance);
            return (wallet.AvailableBalance - frozen, frozen, wallet);
        }

        private static ApiResponse<T>? CheckWithdrawable<T>(decimal amount, decimal withdrawable, decimal frozen, SupplierWallet? wallet)
        {
            if (amount <= 0) return ApiResponse<T>.Fail("Amount must be greater than zero.", 400);
            if (wallet is null) return ApiResponse<T>.Fail("Wallet not found.", 404);
            if (withdrawable < amount)
                return ApiResponse<T>.Fail(
                    frozen > 0
                        ? $"Insufficient withdrawable balance — {wallet.Currency} {frozen:N0} is frozen pending an open dispute."
                        : "Insufficient balance.", 400);
            return null;
        }

        public async Task<ApiResponse<WithdrawalOtpResponseDto>> RequestWithdrawalOtpAsync(Guid supplierId, WithdrawalOtpRequestDto request)
        {
            var (withdrawable, frozen, wallet) = await GetWithdrawableAsync(supplierId);
            var invalid = CheckWithdrawable<WithdrawalOtpResponseDto>(request.Amount, withdrawable, frozen, wallet);
            if (invalid is not null) return invalid;

            var user = await _userManager.FindByIdAsync(supplierId.ToString());
            if (user is null || string.IsNullOrWhiteSpace(user.Email))
                return ApiResponse<WithdrawalOtpResponseDto>.Fail("User not found.", 404);

            var existing = await _repository.Otp.GetOtpByUser(user.Id, EToken.Withdrawal);
            if (existing is not null)
            {
                var wait = existing.CreatedAt + WithdrawalOtpResendCooldown - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    return ApiResponse<WithdrawalOtpResponseDto>.Fail(
                        $"Please wait {Math.Ceiling(wait.TotalSeconds)} seconds before requesting another code.", 429);
                _repository.Otp.DeleteToken(existing);   // only the latest code is ever valid
            }

            var otp = TokenHelpers.GenerateOtp();
            var entry = ObjectsInitializer.InitializeOtpEntry(
                user.Id,
                TokenHelpers.HashToken(otp, _config.JwtKey),
                EToken.Withdrawal,
                WithdrawalOtpExpiryMinutes,
                tokenHash: WithdrawalBindingHash(supplierId, request.Amount, request.Currency));

            await _repository.Otp.CreateToken(entry);
            await _repository.SaveAsync();

            var amountText = $"{(request.Currency ?? "NGN").ToUpperInvariant()} {request.Amount:N2}";
            var html = GetEmailTemplate.GetWithdrawalOtpTemplate(otp, amountText);
            Notifications.SendEmail(user.Email, "Confirm your withdrawal", html, html);

            return ApiResponse<WithdrawalOtpResponseDto>.Ok(new WithdrawalOtpResponseDto
            {
                SentTo = MaskEmail(user.Email),
                ExpiresAt = entry.ExpiresAt
            }, 200, "Verification code sent to your email.");
        }

        public async Task<ApiResponse<string>> RequestWithdrawalAsync(Guid supplierId, WithdrawalRequestDto request)
        {
            var (withdrawable, frozenAmount, wallet) = await GetWithdrawableAsync(supplierId);
            var invalid = CheckWithdrawable<string>(request.Amount, withdrawable, frozenAmount, wallet);
            if (invalid is not null) return invalid;

            // ── Verify the withdrawal OTP ──
            var userId = supplierId.ToString();
            var otpEntry = await _repository.Otp.GetOtpByUser(userId, EToken.Withdrawal);
            if (otpEntry is null)
                return ApiResponse<string>.Fail("Verification code required. Request one with POST wallet/withdrawal/otp.", 400);

            if (otpEntry.ExpiresAt < DateTime.UtcNow || otpEntry.Attempts >= WithdrawalOtpMaxAttempts)
            {
                _repository.Otp.DeleteToken(otpEntry);
                await _repository.SaveAsync();
                return ApiResponse<string>.Fail("Verification code expired. Please request a new one.", 400);
            }

            var codeOk = !string.IsNullOrWhiteSpace(request.Otp)
                && HashesEqual(otpEntry.OtpHash, TokenHelpers.HashToken(request.Otp.Trim(), _config.JwtKey));
            var bindingOk = HashesEqual(otpEntry.TokenHash, WithdrawalBindingHash(supplierId, request.Amount, request.Currency));

            if (!codeOk || !bindingOk)
            {
                otpEntry.Attempts++;
                var remaining = WithdrawalOtpMaxAttempts - otpEntry.Attempts;
                if (remaining <= 0) _repository.Otp.DeleteToken(otpEntry);
                else _repository.Otp.UpdateToken(otpEntry);
                await _repository.SaveAsync();

                if (remaining <= 0)
                    return ApiResponse<string>.Fail("Too many invalid attempts. Please request a new code.", 400);
                return ApiResponse<string>.Fail(
                    codeOk
                        ? $"This code was issued for a different amount. {remaining} attempt(s) left."
                        : $"Invalid verification code. {remaining} attempt(s) left.", 400);
            }

            // Consumed in the same save as the debit, so the code can't be replayed.
            _repository.Otp.DeleteToken(otpEntry);

            wallet!.AvailableBalance -= request.Amount;
            _equipment.UpdateWallet(wallet);

            await _equipment.AddWalletTransactionAsync(new WalletTransaction
            {
                WalletId = wallet.Id,
                Type = "debit",
                Amount = request.Amount,
                Description = "Withdrawal request",
                Currency = request.Currency
            });

            // Also create a payout record
            await _repository.Payout.Create(new Payout
            {
                VendorId = supplierId.ToString(),
                Amount = request.Amount,
                Currency = request.Currency,
                Status = PayoutStatus.Pending
            });

            await _repository.SaveAsync();

            var user = await _userManager.FindByIdAsync(userId);
            if (!string.IsNullOrWhiteSpace(user?.Email))
            {
                var amountText = System.Net.WebUtility.HtmlEncode($"{(request.Currency ?? "NGN").ToUpperInvariant()} {request.Amount:N2}");
                var html = $"<p>A withdrawal of <strong>{amountText}</strong> was requested from your Afrimine wallet on {DateTime.UtcNow:dd MMM yyyy HH:mm} UTC.</p>"
                         + "<p>It will be processed within 24–48 hours. If this wasn't you, contact support immediately and change your password.</p>";
                Notifications.SendEmail(user.Email, "Withdrawal requested", html, html);
            }

            return ApiResponse<string>.Ok("Withdrawal request submitted. Processing within 24-48 hours.");
        }

        public async Task<ApiResponse<IEnumerable<WalletTransactionDto>>> GetWalletTransactionsAsync(Guid supplierId)
        {
            var transactions = await _equipment.GetWalletTransactionsAsync(supplierId);
            return ApiResponse<IEnumerable<WalletTransactionDto>>.Ok(transactions.Select(t => new WalletTransactionDto
            {
                Id = t.Id,
                Type = t.Type,
                Amount = t.Amount,
                Description = t.Description,
                Reference = t.Reference,
                Currency = t.Currency,
                CreatedAt = t.CreatedAt
            }));
        }

        // ── Dashboard ─────────────────────────────────────────────────────────
        public async Task<ApiResponse<SupplierDashboardStatsDto>> GetDashboardStatsAsync(Guid supplierId)
        {
            var totalMachines = await _equipment.CountAssetsAsync(supplierId);
            var activeLeases = await _equipment.CountActiveBookingsAsync(supplierId);
            var wallet = await GetReconciledWalletAsync(supplierId);

            return ApiResponse<SupplierDashboardStatsDto>.Ok(new SupplierDashboardStatsDto
            {
                TotalMachines = totalMachines,
                ActiveLeases = activeLeases,
                CurrentMonthEarnings = wallet?.AvailableBalance ?? 0,
                PendingEscrow = wallet?.PendingBalance ?? 0,
                Currency = "NGN"
            });
        }

        // ── PayScrow ──────────────────────────────────────────────────────────
        public async Task<ApiResponse<string>> ApplyEscrowCodeAsync(string userId, EscrowCodeApplyDto request)
        {
            var success = await _payscrow.ApplyEscrowCodeAsync(request.TransactionId, request.Code);
            return success
                ? ApiResponse<string>.Ok("Escrow code applied. Funds released.")
                : ApiResponse<string>.Fail("Invalid escrow code or transaction not found.", 400);
        }

        public async Task<ApiResponse<object>> GetPayscrowTransactionStatusAsync(string transactionNumber)
        {
            var result = await _payscrow.GetTransactionStatusAsync(transactionNumber);
            return result.Success
                ? ApiResponse<object>.Ok(result)
                : ApiResponse<object>.Fail(result.Error ?? "Failed to get status.", 400);
        }

        public async Task<ApiResponse<object>> CalculatePayscrowChargesAsync(
            string currencyCode, decimal amount, decimal merchantChargePercentage = 0)
        {
            var result = await _payscrow.CalculateChargesAsync(currencyCode, amount, merchantChargePercentage);
            return result.Success
                ? ApiResponse<object>.Ok(result)
                : ApiResponse<object>.Fail(result.Error ?? "Failed to calculate charges.", 400);
        }

        public async Task<ApiResponse<IEnumerable<PayscrowBank>>> GetSupportedBanksAsync()
        {
            var banks = await _payscrow.GetSupportedBanksAsync();
            return ApiResponse<IEnumerable<PayscrowBank>>.Ok(banks);
        }

        // ── Webhook handler ───────────────────────────────────────────────────
        public async Task HandlePayscrowWebhookAsync(PayscrowWebhookPayload payload)
        {
            Booking? booking = null;
            if (!string.IsNullOrWhiteSpace(payload.ExternalReference))
                booking = await _equipment.GetBookingByPayscrowRefAsync(payload.ExternalReference);
            if (booking is null && !string.IsNullOrWhiteSpace(payload.TransactionNumber))
                booking = await _equipment.GetBookingByPayscrowTransactionNumberAsync(payload.TransactionNumber);
            if (booking is null) return;

            var paymentStatus = BookingPaymentStatusHelper.Normalize(payload.PaymentStatus);
            var escrowStatus = BookingPaymentStatusHelper.Normalize(payload.EscrowStatus);
            var status = BookingPaymentStatusHelper.Normalize(payload.Status);

            if (!string.IsNullOrWhiteSpace(payload.TransactionId))
                booking.PayscrowTransactionId = payload.TransactionId;
            if (string.IsNullOrWhiteSpace(booking.PayscrowTransactionNumber) && !string.IsNullOrWhiteSpace(payload.TransactionNumber))
                booking.PayscrowTransactionNumber = payload.TransactionNumber;

            decimal? amountPaid = decimal.TryParse(payload.AmountPaid, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var amt) ? amt : null;

            var changed = true;
            if (escrowStatus is "indispute" or "disputed")
            {
                await ApplyPaymentConfirmedAsync(booking, amountPaid, payload.TransactionNumber);
                booking.PaymentStatus = BookingPaymentStatus.Disputed;
                booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
            }
            else if (escrowStatus is "refunded" || paymentStatus is "refunded")
            {
                booking.PaymentStatus = BookingPaymentStatus.Refunded;
                booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
            }
            else if (paymentStatus is "paid" or "successful" or "success" or "completed" || escrowStatus is "inescrow")
            {
                await ApplyPaymentConfirmedAsync(booking, amountPaid, payload.TransactionNumber);
            }
            else if (paymentStatus is "failed" or "cancelled" or "canceled" or "expired"
                     || status is "terminated" or "cancelled" or "canceled" or "failed")
            {
                if (!BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus))
                {
                    booking.PaymentStatus = BookingPaymentStatus.Failed;
                    booking.PayscrowStatus = PayscrowTransactionStatus.Terminated;
                    booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
                }
            }
            else changed = false;

            if (!changed && string.IsNullOrWhiteSpace(payload.TransactionId)) return;

            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);
            await _repository.SaveAsync();
        }

        public async Task<ApiResponse<BookingPaymentStatusDto>> GetBookingPaymentStatusAsync(string userId, Guid bookingId)
        {
            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<BookingPaymentStatusDto>.Fail("Booking not found.", 404);
            if (booking.MinerId != userId && booking.SupplierId.ToString() != userId)
                return ApiResponse<BookingPaymentStatusDto>.Fail("Access denied.", 403);

            if (await SyncPaymentStatusFromPayscrowAsync(booking))
                await _repository.SaveAsync();

            return ApiResponse<BookingPaymentStatusDto>.Ok(new BookingPaymentStatusDto
            {
                BookingId = booking.Id,
                PaymentStatus = booking.PaymentStatus.ToString(),
                PaymentMessage = BookingPaymentStatusHelper.Message(booking),
                IsPaid = BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus),
                BookingStatus = booking.Status.ToString(),
                PayscrowStatus = booking.PayscrowStatus.ToString(),
                PayscrowTransactionNumber = booking.PayscrowTransactionNumber,
                PaymentLink = BookingPaymentStatusHelper.CanPay(booking) ? booking.PayscrowPaymentLink : null,
                CanPay = BookingPaymentStatusHelper.CanPay(booking),
                TotalAmount = booking.TotalAmount,
                AmountPaid = booking.AmountPaid,
                PaidAt = booking.PaidAt,
                FundsFrozen = booking.FundsFrozen,
                Currency = booking.Currency ?? "NGN",
                UpdatedAt = booking.PaymentStatusUpdatedAt
            });
        }

        /// <summary>
        /// Marks a booking as paid (in escrow) and credits the supplier's pending balance.
        /// Idempotent: PayScrow retries webhooks, and the status sync can race the webhook.
        /// </summary>
        private async Task ApplyPaymentConfirmedAsync(Booking booking, decimal? amountPaid, string? reference)
        {
            if (BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus)) return;

            booking.PaymentStatus = BookingPaymentStatus.InEscrow;
            booking.PayscrowStatus = PayscrowTransactionStatus.InProgress;
            booking.PaidAt = DateTime.UtcNow;
            booking.AmountPaid = amountPaid ?? booking.TotalAmount;
            booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
            // Booking status is not changed here: a paid booking stays Approved until the
            // supplier dispatches it (DispatchBookingAsync moves it to Active).
            booking.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBooking(booking);

            var wallet = await GetOrCreateWalletAsync(booking.SupplierId, booking.Currency);
            wallet.PendingBalance += booking.SupplierPayout;
            _equipment.UpdateWallet(wallet);
            await _equipment.AddWalletTransactionAsync(new WalletTransaction
            {
                WalletId = wallet.Id,
                BookingId = booking.Id,
                Type = "credit",
                Amount = booking.SupplierPayout,
                Description = $"Escrow locked for booking {booking.Id}",
                Reference = reference ?? booking.PayscrowTransactionNumber,
                Currency = booking.Currency ?? "NGN"
            });
        }

        /// <summary>
        /// Fallback for missed webhooks: asks PayScrow for the transaction status of a booking
        /// that we still think is unpaid. Returns true when the booking changed (caller saves).
        /// </summary>
        private async Task<bool> SyncPaymentStatusFromPayscrowAsync(Booking booking)
        {
            if (booking.PaymentStatus != BookingPaymentStatus.AwaitingPayment
                || string.IsNullOrWhiteSpace(booking.PayscrowTransactionNumber))
                return false;

            var result = await _payscrow.GetTransactionStatusAsync(booking.PayscrowTransactionNumber);
            if (!result.Success) return false;

            var status = BookingPaymentStatusHelper.Normalize(result.Status);
            if (result.InEscrow || result.InDispute || status is "inprogress" or "completed" or "finalized" or "paid")
            {
                await ApplyPaymentConfirmedAsync(booking, null, booking.PayscrowTransactionNumber);
                if (result.InDispute)
                {
                    booking.PaymentStatus = BookingPaymentStatus.Disputed;
                    booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
                }
                return true;
            }

            if (status is "terminated" or "cancelled" or "canceled" or "failed" or "expired")
            {
                booking.PaymentStatus = BookingPaymentStatus.Failed;
                booking.PayscrowStatus = PayscrowTransactionStatus.Terminated;
                booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
                _equipment.UpdateBooking(booking);
                return true;
            }

            return false;
        }

        private async Task SyncAwaitingBookingsAsync(Guid? supplierId, string? minerId)
        {
            var awaiting = await _equipment.GetBookingsAwaitingPaymentAsync(supplierId, minerId, 10);
            var changed = false;
            foreach (var b in awaiting)
                changed |= await SyncPaymentStatusFromPayscrowAsync(b);
            if (changed) await _repository.SaveAsync();
        }

        private async Task<SupplierWallet> GetOrCreateWalletAsync(Guid supplierId, string? currency = null)
        {
            var wallet = await _equipment.GetWalletAsync(supplierId);
            if (wallet is not null) return wallet;

            wallet = new SupplierWallet { SupplierId = supplierId, Currency = currency ?? "NGN" };
            await _equipment.CreateWalletAsync(wallet);
            return wallet;
        }

        /// <summary>
        /// Pending balance is derived from bookings (unreleased milestones of paid bookings),
        /// so it stays correct even when a webhook was missed or arrived twice.
        /// </summary>
        private async Task<SupplierWallet> GetReconciledWalletAsync(Guid supplierId)
        {
            await SyncAwaitingBookingsAsync(supplierId, null);

            var wallet = await GetOrCreateWalletAsync(supplierId);
            var pending = await _equipment.ComputeSupplierPendingBalanceAsync(supplierId);
            if (wallet.PendingBalance != pending)
            {
                wallet.PendingBalance = pending;
                _equipment.UpdateWallet(wallet);
            }
            await _repository.SaveAsync();
            return wallet;
        }

        public async Task<ApiResponse<PagedResultDto<AssetResponseDto>>> SearchAssetsAsync(string? q, MachineType? machineType, string? location, decimal? maxDailyRate, bool availableOnly, int page, int pageSize)
        {
            var (items, total) = await _equipment.SearchAssetsAsync(
                q, machineType, location, maxDailyRate, availableOnly, page, pageSize);

            var assetList = items.ToList();

            // Fetch supplier profiles for location data
            var supplierIds = assetList.Select(a => a.SupplierId).Distinct().ToList();
            var profiles = await _repository.Profile.GetByIdsAsync(supplierIds);
            var profileMap = profiles.ToDictionary(p => p.Id, p => p);

            var dtos = assetList.Select(a =>
            {
                var dto = MapToAssetDto(a);
                if (profileMap.TryGetValue(a.SupplierId, out var profile))
                {
                    dto.SupplierCity = profile.StateOrRegion;
                    dto.SupplierYardAddress = profile.OfficeAddress;
                }
                return dto;
            });

            return ApiResponse<PagedResultDto<AssetResponseDto>>.Ok(new PagedResultDto<AssetResponseDto>
            {
                Items = dtos,
                TotalCount = total,
                Page = page,
                PageSize = pageSize
            });
        }

        public async Task<ApiResponse<PagedResultDto<AdminMilestoneItemDto>>> GetAllMilestonesAsync(AdminMilestoneQueryDto query)
        {
            var (bookings, _) = await _equipment.GetAllBookingsAdminAsync(null, null, 1, int.MaxValue);

            var all = new List<AdminMilestoneItemDto>();
            foreach (var b in bookings)
            {
                all.Add(new AdminMilestoneItemDto { BookingId = b.Id.ToString(), MilestoneNumber = 1, Name = "Site Arrival (20%)", Amount = b.Milestone1Amount, Status = b.Milestone1Status.ToString(), ReleasedAt = b.Milestone1ReleasedAt?.ToString("O"), MinerName = b.Miner?.FullName, SupplierName = b.Supplier?.CompanyName, BookingStatus = b.Status.ToString() });
                all.Add(new AdminMilestoneItemDto { BookingId = b.Id.ToString(), MilestoneNumber = 2, Name = "Mid-Term (40%)", Amount = b.Milestone2Amount, Status = b.Milestone2Status.ToString(), ReleasedAt = b.Milestone2ReleasedAt?.ToString("O"), MinerName = b.Miner?.FullName, SupplierName = b.Supplier?.CompanyName, BookingStatus = b.Status.ToString() });
                all.Add(new AdminMilestoneItemDto { BookingId = b.Id.ToString(), MilestoneNumber = 3, Name = "Completion (40%)", Amount = b.Milestone3Amount, Status = b.Milestone3Status.ToString(), ReleasedAt = b.Milestone3ReleasedAt?.ToString("O"), MinerName = b.Miner?.FullName, SupplierName = b.Supplier?.CompanyName, BookingStatus = b.Status.ToString() });
            }

            if (!string.IsNullOrWhiteSpace(query.Status))
                all = all.Where(x => x.Status.Equals(query.Status, StringComparison.OrdinalIgnoreCase)).ToList();

            var total = all.Count;
            var page = all.OrderByDescending(x => x.ReleasedAt)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();

            return ApiResponse<PagedResultDto<AdminMilestoneItemDto>>.Ok(new PagedResultDto<AdminMilestoneItemDto>
            {
                Items = page,
                TotalCount = total,
                Page = query.Page,
                PageSize = query.PageSize
            });
        }

        public async Task<ApiResponse<string>> AdminReleaseMilestoneAsync(string adminId, Guid bookingId, int milestoneNumber)
        {
            if (milestoneNumber is < 1 or > 3)
                return ApiResponse<string>.Fail("milestoneNumber must be 1, 2 or 3.", 400);

            var booking = await _equipment.GetBookingDetailAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);

            var currentStatus = milestoneNumber switch
            {
                1 => booking.Milestone1Status,
                2 => booking.Milestone2Status,
                3 => booking.Milestone3Status,
                _ => MilestoneStatus.Locked
            };
            if (currentStatus == MilestoneStatus.Released)
                return ApiResponse<string>.Fail("This milestone has already been released.", 409);

            await ReleaseMilestoneAsync(booking, milestoneNumber);
            _equipment.UpdateBooking(booking);
            await _repository.SaveAsync();

            return ApiResponse<string>.Ok($"Milestone {milestoneNumber} manually released by admin.");
        }


        // ── Private helpers ───────────────────────────────────────────────────
        private async Task ReleaseMilestoneAsync(Booking booking, int milestoneNumber)
        {
            var wallet = await _equipment.GetWalletAsync(booking.SupplierId);
            if (wallet is null) return;

            decimal amount = milestoneNumber switch
            {
                1 => booking.Milestone1Amount,
                2 => booking.Milestone2Amount,
                3 => booking.Milestone3Amount,
                _ => 0
            };

            wallet.PendingBalance = Math.Max(0, wallet.PendingBalance - amount);
            wallet.AvailableBalance += amount;
            _equipment.UpdateWallet(wallet);

            await _equipment.AddWalletTransactionAsync(new WalletTransaction
            {
                WalletId = wallet.Id,
                BookingId = booking.Id,
                Type = "credit",
                Amount = amount,
                Description = $"Milestone {milestoneNumber} released for booking {booking.Id}",
                Reference = booking.PayscrowTransactionNumber,
                Currency = booking.Currency ?? "NGN"
            });

            switch (milestoneNumber)
            {
                case 1:
                    booking.Milestone1Status = MilestoneStatus.Released;
                    booking.Milestone1ReleasedAt = DateTime.UtcNow;
                    break;
                case 2:
                    booking.Milestone2Status = MilestoneStatus.Released;
                    booking.Milestone2ReleasedAt = DateTime.UtcNow;
                    break;
                case 3:
                    booking.Milestone3Status = MilestoneStatus.Released;
                    booking.Milestone3ReleasedAt = DateTime.UtcNow;
                    break;
            }

            if (booking.PaymentStatus is BookingPaymentStatus.InEscrow
                or BookingPaymentStatus.PartiallyReleased or BookingPaymentStatus.Released)
                BookingPaymentStatusHelper.SetFromMilestones(booking);
        }

        private static SupplierProfileResponseDto MapToSupplierProfileDto(SupplierProfile p) => new()
        {
            UserId = p.UserId,
            CompanyName = p.CompanyName,
            BusinessPhone = p.BusinessPhone,
            BusinessEmail = p.BusinessEmail,
            PrimaryBaseCity = p.PrimaryBaseCity,
            YardAddress = p.YardAddress,
            Latitude = p.Latitude,
            Longitude = p.Longitude,
            CacCertificateUrl = p.CacCertificateUrl,
            Status = p.Status.ToString(),
            OnboardingStep = p.OnboardingStep,
            CacCertificatePublicId = p.CacCertificatePublicId,
            IsSubmitted = p.IsSubmitted,
            RejectionReason = p.RejectionReason,
            BankName = p.BankName,
            BankCode = p.BankCode,
            BankAccountNumber = p.BankAccountNumber,
            BankAccountName = p.BankAccountName,
            OfficeAddress = p.OfficeAddress,
            DateOfBirth = p.DateOfBirth,
            DocumentType = p.DocumentType,
            DocumentIdNumber = p.DocumentIdNumber,
            DocumentUrl = p.DocumentUrl,
            DocumentFileName = p.DocumentFileName,
            DocumentPublicId = p.DocumentPublicId,
            DocumentFileSizeBytes = p.DocumentFileSizeBytes,
            ProfilePhotoUrl = p.ProfilePhotoUrl,
            Country = p.Country,
            BusinessType = p.BusinessType,
            StateOrRegion = p.StateOrRegion,
            Website = p.Website,
            VendorType = VendorType.EquipmentSupplier,
            KycStatus = KycStatus.NotStarted,
            IsComplete = p.IsSubmitted
        };

        private static AssetResponseDto MapToAssetDto(Asset a) => new()
        {
            Id = a.Id,
            MachineType = a.MachineType.ToString(),
            Brand = a.Brand,
            Model = a.Model,
            YearOfManufacture = a.YearOfManufacture,
            EngineHours = a.EngineHours,
            HasCertifiedOperator = a.HasCertifiedOperator,
            Status = a.Status.ToString(),
            DailyRentalRate = a.DailyRentalRate,
            MobilizationFeePerKm = a.MobilizationFeePerKm,
            FrontPhotoUrl = a.FrontPhotoUrl,
            SidePhotoUrl = a.SidePhotoUrl,
            SerialPlatePhotoUrl = a.SerialPlatePhotoUrl,
            Description = a.Description,
            CreatedAt = a.CreatedAt
        };

        private static OperatorResponseDto MapToOperatorDto(Operator o) => new()
        {
            Id = o.Id,
            FullName = o.FullName,
            PhoneNumber = o.PhoneNumber,
            LicenseNumber = o.LicenseNumber,
            LicenseCategory = o.LicenseCategory,
            YearsOfExperience = o.YearsOfExperience,
            VettingStatus = o.VettingStatus.ToString(),
            PassedVetting = o.PassedVetting,
            LicenseDocumentUrl = o.LicenseDocumentUrl,
            Guarantors = o.Guarantors?.Select(g => new GuarantorDto
            {
                Id = g.Id,
                FullName = g.FullName,
                PhoneNumber = g.PhoneNumber,
                Occupation = g.Occupation,
                IdType = g.IdType
            }).ToList() ?? new()
        };

        private static BookingResponseDto MapToBookingDto(Booking b) => new()
        {
            Id = b.Id,
            AssetId = b.AssetId,
            AssetName = b.Asset != null ? $"{b.Asset.Brand} {b.Asset.Model}" : string.Empty,
            MinerName = b.Miner?.FullName ?? string.Empty,
            SupplierName = b.Supplier?.CompanyName ?? string.Empty,
            StartDate = b.StartDate,
            EndDate = b.EndDate,
            TotalDays = b.TotalDays,
            RentalFee = b.RentalFee,
            MobilizationFee = b.MobilizationFee,
            TotalAmount = b.TotalAmount,
            PlatformFee = b.PlatformFee,
            SupplierPayout = b.SupplierPayout,
            Status = b.Status.ToString(),
            PaymentLink = BookingPaymentStatusHelper.CanPay(b) ? b.PayscrowPaymentLink : null,
            CanPay = BookingPaymentStatusHelper.CanPay(b),
            PayscrowTransactionNumber = b.PayscrowTransactionNumber,
            SiteAddress = b.SiteAddress,
            Currency = b.Currency ?? "NGN",
            CreatedAt = b.CreatedAt,
            PaymentStatus = b.PaymentStatus.ToString(),
            PaymentMessage = BookingPaymentStatusHelper.Message(b),
            IsPaid = BookingPaymentStatusHelper.IsPaid(b.PaymentStatus),
            AmountPaid = b.AmountPaid,
            PaidAt = b.PaidAt,
            FundsFrozen = b.FundsFrozen,
            NextMilestone = BuildNextMilestone(b)
        };

        private static NextMilestoneDto? BuildNextMilestone(Booking b)
        {
            if (b.Milestone1Status != MilestoneStatus.Released)
                return new NextMilestoneDto
                {
                    Number = 1, Name = "Site Arrival (20%)", Amount = b.Milestone1Amount,
                    Status = b.Milestone1Status.ToString(), ReleasedBy = "site-arrival",
                    Description = "Released on site arrival"
                };
            if (b.Milestone2Status != MilestoneStatus.Released)
                return new NextMilestoneDto
                {
                    Number = 2, Name = "Mid-Term (40%)", Amount = b.Milestone2Amount,
                    Status = b.Milestone2Status.ToString(), ReleasedBy = "daily-check",
                    ExpectedOn = b.StartDate.Date.AddDays(4),   // day 5 of the lease (see SubmitDailyCheckAsync)
                    Description = "Released on Day 5"
                };
            if (b.Milestone3Status != MilestoneStatus.Released)
                return new NextMilestoneDto
                {
                    Number = 3, Name = "Completion (40%)", Amount = b.Milestone3Amount,
                    Status = b.Milestone3Status.ToString(), ReleasedBy = "return-clearance",
                    ExpectedOn = b.EndDate,
                    Description = "Released on return clearance"
                };
            return null;
        }

        private static BookingDetailDto MapToBookingDetailDto(Booking b)
        {
            var dto = new BookingDetailDto
            {
                Id = b.Id,
                AssetId = b.AssetId,
                AssetName = b.Asset != null ? $"{b.Asset.Brand} {b.Asset.Model}" : string.Empty,
                MinerName = b.Miner?.FullName ?? string.Empty,
                SupplierName = b.Supplier?.CompanyName ?? string.Empty,
                StartDate = b.StartDate,
                EndDate = b.EndDate,
                TotalDays = b.TotalDays,
                RentalFee = b.RentalFee,
                MobilizationFee = b.MobilizationFee,
                TotalAmount = b.TotalAmount,
                PlatformFee = b.PlatformFee,
                SupplierPayout = b.SupplierPayout,
                Status = b.Status.ToString(),
                PaymentLink = BookingPaymentStatusHelper.CanPay(b) ? b.PayscrowPaymentLink : null,
                CanPay = BookingPaymentStatusHelper.CanPay(b),
                PayscrowTransactionNumber = b.PayscrowTransactionNumber,
                SiteAddress = b.SiteAddress,
                Currency = b.Currency ?? "NGN",
                CreatedAt = b.CreatedAt,
                PaymentStatus = b.PaymentStatus.ToString(),
                PaymentMessage = BookingPaymentStatusHelper.Message(b),
                IsPaid = BookingPaymentStatusHelper.IsPaid(b.PaymentStatus),
                AmountPaid = b.AmountPaid,
                PaidAt = b.PaidAt,
                FundsFrozen = b.FundsFrozen,
                NextMilestone = BuildNextMilestone(b),
                LogisticsStatus = b.LogisticsStatus.ToString(),
                GitInsuranceActive = b.GitInsuranceActive,
                InsurancePolicyNumber = b.InsurancePolicyNumber,
                Milestone1 = new MilestoneDto { Name = "Site Arrival (20%)",
                    Amount = b.Milestone1Amount,
                    Status = b.Milestone1Status.ToString(),
                    ReleasedAt = b.Milestone1ReleasedAt,
                    Description = "Released on site arrival" },
                Milestone2 = new MilestoneDto { Name = "Mid-Term (40%)",
                    Amount = b.Milestone2Amount,
                    Status = b.Milestone2Status.ToString(),
                    ReleasedAt = b.Milestone2ReleasedAt,
                    Description = "Released on Day 5" },
                Milestone3 = new MilestoneDto { Name = "Completion (40%)",
                    Amount = b.Milestone3Amount,
                    Status = b.Milestone3Status.ToString(),
                    ReleasedAt = b.Milestone3ReleasedAt,
                    Description = "Released on return clearance" },
                PaymentBreakdown = new PaymentBreakdownDto
                {
                    TotalEscrow = b.TotalAmount,
                    PlatformFee = b.PlatformFee,
                    SupplierShare = b.SupplierPayout,
                    Milestone1Amount = b.Milestone1Amount,
                    Milestone2Amount = b.Milestone2Amount,
                    Milestone3Amount = b.Milestone3Amount,
                    Currency = b.Currency ?? "NGN"
                }
            };
            return dto;
        }

        public async Task<ApiResponse<string>> FreezeBookingFundsAsync(string adminId, Guid bookingId, string? reason)
        {
            var booking = await _equipment.GetBookingByIdAdminAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);

            booking.FundsFrozen = true;
            booking.FundsFrozenAt = DateTime.UtcNow;
            booking.FundsFrozenReason = string.IsNullOrWhiteSpace(reason) ? "Frozen by admin" : reason;
            _equipment.UpdateBooking(booking);
            await _repository.SaveAsync();
            return ApiResponse<string>.Ok("Disputed funds frozen. They can't be withdrawn until released.");
        }

        public async Task<ApiResponse<string>> ReleaseBookingFundsAsync(string adminId, Guid bookingId)
        {
            var booking = await _equipment.GetBookingByIdAdminAsync(bookingId);
            if (booking is null) return ApiResponse<string>.Fail("Booking not found.", 404);

            booking.FundsFrozen = false;
            booking.FundsFrozenAt = null;
            booking.FundsFrozenReason = null;
            if (booking.PaymentStatus == BookingPaymentStatus.RefundPending)
            {
                // Admin processed the buyer refund on PayScrow, then released the hold.
                booking.PaymentStatus = BookingPaymentStatus.Refunded;
                booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
            }
            else if (booking.PaymentStatus == BookingPaymentStatus.Disputed)
            {
                BookingPaymentStatusHelper.SetFromMilestones(booking);
            }
            _equipment.UpdateBooking(booking);
            await _repository.SaveAsync();
            return ApiResponse<string>.Ok("Funds released. The vendor can withdraw them again.");
        }

        public async Task<ApiResponse<string>> ResolveBookingDisputeAsync(string adminId, Guid disputeId, string resolution, string? adminNote)
        {
            var dispute = await _equipment.GetBookingDisputeByIdAdminAsync(disputeId);
            if (dispute is null) return ApiResponse<string>.Fail("Dispute not found.", 404);

            var r = resolution.Trim().ToLowerInvariant();
            var favorVendor = r is "vendor" or "release";
            var favorBuyer = r is "buyer" or "refund";
            if (!favorVendor && !favorBuyer)
                return ApiResponse<string>.Fail("Resolution must be 'vendor' or 'buyer'.", 400);

            dispute.Status = favorVendor ? DisputeStatus.ResolvedVendor : DisputeStatus.ResolvedBuyer;
            dispute.Resolution = adminNote;
            dispute.ResolvedById = adminId;
            dispute.ResolvedAt = DateTime.UtcNow;
            dispute.UpdatedAt = DateTime.UtcNow;
            _equipment.UpdateBookingDispute(dispute);

            var booking = dispute.Booking;
            if (favorVendor)
            {
                booking.FundsFrozen = false;
                booking.FundsFrozenAt = null;
                booking.FundsFrozenReason = null;
                if (BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus))
                    BookingPaymentStatusHelper.SetFromMilestones(booking);
                _equipment.UpdateBooking(booking);
            }
            else if (BookingPaymentStatusHelper.IsPaid(booking.PaymentStatus))
            {
                booking.PaymentStatus = BookingPaymentStatus.RefundPending;
                booking.PaymentStatusUpdatedAt = DateTime.UtcNow;
                _equipment.UpdateBooking(booking);
            }
            await _repository.SaveAsync();

            if (!favorVendor)
                return ApiResponse<string>.Ok(
                    "Dispute resolved in favour of the buyer. Funds stay frozen. Process the refund manually via Payscrow, then use Release Funds.");

            int? nextMilestone = booking.Milestone1Status != MilestoneStatus.Released ? 1
                : booking.Milestone2Status != MilestoneStatus.Released ? 2
                : booking.Milestone3Status != MilestoneStatus.Released ? 3
                : (int?)null;

            if (nextMilestone is null)
                return ApiResponse<string>.Ok("Dispute resolved in favour of the vendor. All milestones were already released.");

            var release = await AdminReleaseMilestoneAsync(adminId, booking.Id, nextMilestone.Value);
            return release.Success
                ? ApiResponse<string>.Ok($"Dispute resolved in favour of the vendor. Milestone {nextMilestone} released.")
                : ApiResponse<string>.Ok($"Dispute resolved in favour of the vendor, but the milestone release failed: {release.Message}");
        }

        private static BookingDisputeResponseDto MapToDisputeDto(BookingDispute d) => new()
        {
            Id = d.Id,
            RaisedByRole = d.RaisedByRole,
            Description = d.Description,
            Status = d.Status.ToString(),
            Resolution = d.Resolution,
            ResolvedAt = d.ResolvedAt,
            CreatedAt = d.CreatedAt
        };

        private const string ESCROW_BANK_CODE = "058";
        private const string ESCROW_ACCOUNT_NUMBER = "0138272990";
        private const string ESCROW_ACCOUNT_NAME = "GTB";
    }
}
