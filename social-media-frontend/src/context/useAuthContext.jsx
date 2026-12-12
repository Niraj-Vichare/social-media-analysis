import authService from "@/api/authService";
import { createContext, useContext, useEffect, useState } from "react";

const AuthContext = createContext();


export function useAuth() {
    return useContext(AuthContext);
}

export function AuthProvider({ children }) {
    const [currentUser, setCurrentUser] = useState(null);
    const [loading, setLoading] = useState(true);
    const [isAuthenticated, setIsAuthenticated] = useState(false);

    useEffect(() => {
        initializeAuth();
    }, []);

    const initializeAuth = async () => {
        try {
            const isAuth = await authService.checkAuthStatus();
            if (isAuth) {
                const creator = await authService.getCreatorProfile();
                setCurrentUser(creator);
                setIsAuthenticated(true);
            } else {
                setCurrentUser(null);
                setIsAuthenticated(false);
            }

        } catch (error) {
            //console.error("Error initializing authentication:", error);
            setCurrentUser(null);
            setIsAuthenticated(false);
        } finally {
            setLoading(false);
            setIsAuthenticated(true);
        }
    }

    const logout = async () => {
        authService.logout();
        setCurrentUser(null);
        setIsAuthenticated(false);

    }

    const value = {
        currentUser,
        isAuthenticated,
        loading,
        logout
    };

    return (
        <AuthContext.Provider value={value}>
            {children}
        </AuthContext.Provider>
    )

}


