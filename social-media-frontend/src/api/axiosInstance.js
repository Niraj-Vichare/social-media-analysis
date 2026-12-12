import axios from "axios";

const API_BASE_URL =
    import.meta.env.VITE_API_BASE_URL ||
    "http://localhost:5000";

const axiosInstance = axios.create({
    baseURL: API_BASE_URL,
    headers: {
        "Content-Type": "application/json",
    },
    withCredentials: true,
    timeout: 10000,
});

axiosInstance.interceptors.request.use(
    (config) => {
        const creatorId =
            localStorage.getItem("currentCreatorId");

        if (creatorId) {
            config.headers["X-Creator-Id"] = creatorId;
        }

        config.metadata = {
            startTime: Date.now(),
        };

        return config;
    },
    (error) => {
        console.error("Request interceptor error:", error);
        return Promise.reject(error);
    }
);

axiosInstance.interceptors.response.use(
    (response) => response,
    (error) => {
        const status = error.response?.status;

        switch (status) {
            case 401:
                console.error("Unauthorized");

                localStorage.removeItem("currentCreatorId");

                window.location.href = "/login";
                break;

            case 403:
                console.error("Forbidden");
                break;

            case 500:
                console.error("Internal server error");
                break;

            default:
                console.error("API Error:", error);
        }

        return Promise.reject(error);
    }
);

export default axiosInstance;