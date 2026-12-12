import axiosInstance from "./axiosInstance";
import { oauthService } from "./oauthService";

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL;

class AuthService {
    constructor() {
        this.apiBaseUrl = API_BASE_URL;
        this.currentCreator = null;
        this.currentPermissions = [];
    }

    async checkAuthStatus() {
        try {
            const profile = await this.getCreatorProfile();

            if (profile?.data) {
                this.currentCreator = profile.data;
                return true;
            }

            return false;
        } catch (error) {
            //console.error("Auth check failed:", error);
            this.currentCreator = null;
            return false;
        }
    }

    async signInWithGoogle() {
        try {
            return await oauthService.signInGoogle();
        } catch (error) {
            console.error("Google sign-in error:", error);
            throw new Error("Google sign-in failed");
        }
    }

    async getCreatorProfile() {
        try {
            const response = await axiosInstance.get("/creator/profile");

            const { isSuccess, statusCode, data } = response.data;

            if (isSuccess && statusCode === 200 && data) {
                this.currentCreator = data;
            }

            return response.data;
        } catch (error) {
            console.error("Error getting creator profile:", error);
            throw error;
        }
    }

    logout() {
        this.currentCreator = null;
        this.currentPermissions = [];
        // Removal of the session
        //localStorage.removeItem("currentCreatorId");
    }

    isAuthenticated() {
        return !!this.currentCreator;
    }

    getCurrentCreator() {
        return this.currentCreator;
    }
}

const authService = new AuthService();

export default authService;